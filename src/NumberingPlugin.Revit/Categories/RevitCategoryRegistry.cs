using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Revit.Categories;

/// <summary>
/// Единый декларативный реестр поддерживаемых категорий.
/// Для добавления новой категории достаточно добавить одну запись в массив Definitions.
/// </summary>
internal sealed class RevitCategoryRegistry : ICategoryRegistry
{
    /// <summary>Определения всех поддерживаемых категорий: стены, двери, окна, помещения.</summary>
    private static readonly IReadOnlyList<RevitCategoryDefinition> Definitions = new RevitCategoryDefinition[]
    {
        new(
            Key: "Walls",
            DisplayName: "Стены",
            BuiltInCategory: BuiltInCategory.OST_Walls,
            TargetParameter: BuiltInParameter.ALL_MODEL_MARK,
            TargetParameterDisplayName: "Mark",
            DefaultTemplate: "С-{Уровень}-{N:000}",
            LocationStrategy: LocationExtractionStrategy.CurveMidpoint),
        new(
            Key: "Doors",
            DisplayName: "Двери",
            BuiltInCategory: BuiltInCategory.OST_Doors,
            TargetParameter: BuiltInParameter.ALL_MODEL_MARK,
            TargetParameterDisplayName: "Mark",
            DefaultTemplate: "Д-{Уровень}-{N:000}",
            LocationStrategy: LocationExtractionStrategy.Point),
        new(
            Key: "Windows",
            DisplayName: "Окна",
            BuiltInCategory: BuiltInCategory.OST_Windows,
            TargetParameter: BuiltInParameter.ALL_MODEL_MARK,
            TargetParameterDisplayName: "Mark",
            DefaultTemplate: "ОК-{Уровень}-{N:000}",
            LocationStrategy: LocationExtractionStrategy.Point),
        new(
            Key: "Rooms",
            DisplayName: "Помещения",
            BuiltInCategory: BuiltInCategory.OST_Rooms,
            TargetParameter: BuiltInParameter.ROOM_NUMBER,
            TargetParameterDisplayName: "Номер",
            DefaultTemplate: "{Уровень}.{N:00}",
            LocationStrategy: LocationExtractionStrategy.Point,
            ElementFilter: IsPlacedAndEnclosedRoom)
    };

    /// <summary>
    /// Фильтр помещений: в нумерацию попадают только размещенные (есть Location), привязанные к уровню
    /// помещения ненулевой площади — неразмещенные Room-заглушки исключаются.
    /// </summary>
    private static bool IsPlacedAndEnclosedRoom(Element element) =>
        element is Room room
        && room.Location is not null
        && room.LevelId != ElementId.InvalidElementId
        && room.Area > 1e-6;

    /// <summary>Доменное представление категорий (CategoryDescriptor) — строится из Definitions один раз.</summary>
    private static readonly IReadOnlyList<CategoryDescriptor> Descriptors = Definitions
        .Select(d => new CategoryDescriptor(d.Key, d.DisplayName, d.TargetParameterDisplayName, d.DefaultTemplate))
        .ToArray();

    /// <inheritdoc />
    public IReadOnlyList<CategoryDescriptor> GetAll() => Descriptors;

    /// <inheritdoc />
    public CategoryDescriptor GetByKey(string key)
    {
        var def = GetDefinition(key);
        return new CategoryDescriptor(def.Key, def.DisplayName, def.TargetParameterDisplayName, def.DefaultTemplate);
    }

    /// <summary>
    /// Revit-определение категории по ключу (без учета регистра) — для Reader/Writer.
    /// Неизвестный ключ возвращает первое определение, что согласуется с GetCategoryOrDefault.
    /// </summary>
    public RevitCategoryDefinition GetDefinition(string key)
    {
        for (int i = 0; i < Definitions.Count; i++)
        {
            if (Definitions[i].Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return Definitions[i];
            }
        }

        return Definitions[0];
    }
}
