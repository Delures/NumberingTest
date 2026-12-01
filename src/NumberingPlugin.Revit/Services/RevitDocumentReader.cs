using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Revit.Categories;
using NumberingPlugin.Revit.Compatibility;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Читает документ через Revit API: состояние активного документа, снапшоты элементов категории
/// (имя, уровень, значение целевого параметра, позиция, доступность записи) и сырое выделение модели.
/// Все методы вызываются только из основного потока Revit — через <see cref="RevitExternalEventQueue"/>.
/// </summary>
internal sealed class RevitDocumentReader
{
    /// <summary>Коэффициент перевода внутренних единиц Revit (футы) в миллиметры.</summary>
    private const double FeetToMillimeters = 304.8;

    private readonly RevitCategoryRegistry _categoryRegistry;

    public RevitDocumentReader(RevitCategoryRegistry categoryRegistry)
    {
        _categoryRegistry = categoryRegistry;
    }

    /// <summary>Состояние активного документа UI-приложения.</summary>
    public DocumentStatus GetDocumentStatus(UIApplication uiApp) =>
        GetDocumentStatus(uiApp.ActiveUIDocument?.Document);

    /// <summary>
    /// Проверяет пригодность документа для нумерации: нет документа, документ семейства (.rfa)
    /// или открытие только для чтения — каждый случай со своим текстом <c>UnsupportedReason</c> для UI.
    /// </summary>
    public DocumentStatus GetDocumentStatus(Document? doc)
    {
        if (doc is null)
        {
            return new DocumentStatus(
                HasActiveDocument: false,
                IsSupported: false,
                UnsupportedReason: "Откройте проект Revit (.rvt), чтобы начать нумерацию.",
                Document: null);
        }

        var identity = new DocumentIdentity(doc.GetDocumentKey(), doc.Title, doc.PathName ?? string.Empty);

        if (doc.IsFamilyDocument)
        {
            return new DocumentStatus(
                HasActiveDocument: true,
                IsSupported: false,
                UnsupportedReason: "Редактирование семейств (.rfa) не поддерживается. Переключитесь на документ проекта.",
                Document: identity);
        }

        if (doc.IsReadOnly)
        {
            return new DocumentStatus(
                HasActiveDocument: true,
                IsSupported: false,
                UnsupportedReason: "Документ открыт только для чтения. Изменение параметров невозможно.",
                Document: identity);
        }

        return new DocumentStatus(
            HasActiveDocument: true,
            IsSupported: true,
            UnsupportedReason: null,
            Document: identity);
    }

    /// <summary>
    /// Читает категорию: собирает все экземпляры через FilteredElementCollector, отсеивает их
    /// предикатом определения категории (<c>ElementFilter</c>) и строит <see cref="ElementSnapshot"/> —
    /// имя, уровень с отметкой в мм, текущее значение целевого параметра, позиция в мм,
    /// признак доступности параметра для записи. Дополнительно читает сырое выделение модели
    /// (без фильтра по категории — его применяет ViewModel).
    /// При неподдерживаемом документе возвращает пустой результат с соответствующим статусом.
    /// </summary>
    public CategoryLoadResult ReadCategory(UIApplication uiApp, string categoryKey)
    {
        var sw = Stopwatch.StartNew();
        UIDocument? uiDoc = uiApp.ActiveUIDocument;
        DocumentStatus status = GetDocumentStatus(uiDoc?.Document);

        if (!status.HasActiveDocument || !status.IsSupported || uiDoc?.Document is null)
        {
            sw.Stop();
            return new CategoryLoadResult(
                status,
                categoryKey,
                Array.Empty<ElementSnapshot>(),
                Array.Empty<long>(),
                sw.ElapsedMilliseconds);
        }

        Document doc = uiDoc.Document;
        RevitCategoryDefinition catDef = _categoryRegistry.GetDefinition(categoryKey);

        Dictionary<long, (string Name, double ElevationMm)> levelCache = BuildLevelCache(doc);
        IList<Element> elements = new FilteredElementCollector(doc)
            .OfCategory(catDef.BuiltInCategory)
            .WhereElementIsNotElementType()
            .ToElements();

        var snapshots = new List<ElementSnapshot>(elements.Count);
        for (int i = 0; i < elements.Count; i++)
        {
            Element elem = elements[i];
            if (catDef.ElementFilter is not null && !catDef.ElementFilter(elem))
            {
                continue;
            }

            long id = elem.Id.GetIdValue();
            string name = ResolveElementName(elem, id);

            (long? levelId, string? levelName, double? elevationMm) = ResolveLevel(elem, levelCache);

            Parameter? targetParam = elem.get_Parameter(catDef.TargetParameter);
            string currentValue = targetParam?.AsString() ?? string.Empty;

            bool isReadOnly;
            string? readOnlyReason = null;
            if (targetParam is null)
            {
                isReadOnly = true;
                readOnlyReason = $"Параметр '{catDef.TargetParameterDisplayName}' отсутствует у элемента";
            }
            else if (targetParam.IsReadOnly)
            {
                isReadOnly = true;
                readOnlyReason = $"Параметр '{catDef.TargetParameterDisplayName}' доступен только для чтения";
            }
            else
            {
                isReadOnly = false;
            }

            Point3D? position = RevitElementLocationExtractor.TryGetPositionMm(elem, catDef.LocationStrategy);
            Point3D? visualCenter = RevitElementLocationExtractor.TryGetVisualCenterMm(elem, catDef.LocationStrategy, position);

            snapshots.Add(new ElementSnapshot(
                Id: id,
                Name: name,
                LevelId: levelId,
                LevelName: levelName,
                LevelElevationMm: elevationMm,
                CurrentValue: currentValue,
                Position: position,
                IsParameterReadOnly: isReadOnly,
                ReadOnlyReason: readOnlyReason,
                VisualCenter: visualCenter));
        }

        ICollection<ElementId> selection = uiDoc.Selection.GetElementIds();
        var selectedIds = new List<long>(selection.Count);
        foreach (ElementId selectedId in selection)
        {
            selectedIds.Add(selectedId.GetIdValue());
        }

        sw.Stop();
        return new CategoryLoadResult(status, catDef.Key, snapshots, selectedIds, sw.ElapsedMilliseconds);
    }

    /// <summary>
    /// Кэш всех уровней документа: Id → (имя, отметка в мм). Строится один раз на чтение категории,
    /// чтобы определение уровня каждого элемента было словарным поиском, а не повторным запросом к Revit.
    /// </summary>
    private static Dictionary<long, (string Name, double ElevationMm)> BuildLevelCache(Document doc)
    {
        var cache = new Dictionary<long, (string Name, double ElevationMm)>();
        IList<Element> levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).ToElements();

        for (int i = 0; i < levels.Count; i++)
        {
            if (levels[i] is Level level)
            {
                cache[level.Id.GetIdValue()] = (level.Name, level.Elevation * FeetToMillimeters);
            }
        }

        return cache;
    }

    /// <summary>
    /// Отображаемое имя элемента: для помещений — параметр ROOM_NAME (у Room свойство Name содержит тип),
    /// иначе имя типа элемента; при пустом значении — «Элемент #id».
    /// </summary>
    private static string ResolveElementName(Element elem, long id)
    {
        if (elem is Room room)
        {
            string? roomName = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString();
            if (!string.IsNullOrWhiteSpace(roomName))
            {
                return roomName!;
            }
        }

        string name = elem.Name;
        return string.IsNullOrWhiteSpace(name) ? $"Элемент #{id}" : name;
    }

    /// <summary>
    /// Определяет уровень элемента по цепочке фолбэков: <c>Element.LevelId</c> → встроенные параметры
    /// (WALL_BASE_CONSTRAINT, FAMILY_LEVEL_PARAM, INSTANCE_REFERENCE_LEVEL_PARAM, SCHEDULE_LEVEL_PARAM)
    /// → уровень хоста у FamilyInstance. Возвращает (Id, имя, отметка в мм) либо (null, null, null),
    /// если уровень определить не удалось — планировщик группирует такие элементы в отдельную корзину.
    /// </summary>
    private static (long? LevelId, string? LevelName, double? ElevationMm) ResolveLevel(
        Element elem,
        Dictionary<long, (string Name, double ElevationMm)> levelCache)
    {
        ElementId candidateId = elem.LevelId;

        if (candidateId == ElementId.InvalidElementId)
        {
            candidateId = TryGetLevelIdFromParameter(elem, BuiltInParameter.WALL_BASE_CONSTRAINT)
                          ?? TryGetLevelIdFromParameter(elem, BuiltInParameter.FAMILY_LEVEL_PARAM)
                          ?? TryGetLevelIdFromParameter(elem, BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)
                          ?? TryGetLevelIdFromParameter(elem, BuiltInParameter.SCHEDULE_LEVEL_PARAM)
                          ?? ElementId.InvalidElementId;
        }

        if (candidateId == ElementId.InvalidElementId && elem is FamilyInstance fi && fi.Host is not null)
        {
            candidateId = fi.Host.LevelId;
        }

        if (candidateId != ElementId.InvalidElementId)
        {
            long numericId = candidateId.GetIdValue();
            if (levelCache.TryGetValue(numericId, out var info))
            {
                return (numericId, info.Name, info.ElevationMm);
            }
        }

        return (null, null, null);
    }

    /// <summary>Значение параметра типа ElementId, если параметр существует и содержит валидную ссылку; иначе null.</summary>
    private static ElementId? TryGetLevelIdFromParameter(Element elem, BuiltInParameter bip)
    {
        Parameter? p = elem.get_Parameter(bip);
        if (p is not null && p.StorageType == StorageType.ElementId)
        {
            ElementId val = p.AsElementId();
            if (val != ElementId.InvalidElementId)
            {
                return val;
            }
        }

        return null;
    }
}
