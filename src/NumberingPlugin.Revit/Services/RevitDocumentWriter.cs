using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Revit.Categories;
using NumberingPlugin.Revit.Compatibility;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Записывает нумерацию в модель одной транзакцией: с проверками worksharing (занятость элементов),
/// подавлением предупреждений Revit и повторным чтением категории после записи.
/// Вызывается только из основного потока Revit — через <see cref="RevitExternalEventQueue"/>.
/// </summary>
internal sealed class RevitDocumentWriter
{
    private readonly RevitCategoryRegistry _categoryRegistry;
    private readonly RevitDocumentReader _reader;

    public RevitDocumentWriter(RevitCategoryRegistry categoryRegistry, RevitDocumentReader reader)
    {
        _categoryRegistry = categoryRegistry;
        _reader = reader;
    }

    /// <summary>
    /// Основной сценарий записи. Порядок:
    /// 1. Страж-проверки до транзакции: нет/не поддерживается документ → отмена; активный документ
    ///    сменился (Key ≠ ExpectedDocument) → отмена для защиты модели.
    /// 2. Пре-фильтр элементов: удален, устарел/удален в центральной модели, занят другим пользователем,
    ///    параметр отсутствует или только для чтения — все в <c>Skipped</c> с причиной; пригодные —
    ///    пакетный CheckoutElements в worksharing-модели.
    /// 3. Транзакция «Нумерация элементов» с RevitFailuresPreprocessor: повторная проверка занятости
    ///    и доступности параметра; значение, равное текущему, не пишется (UnchangedCount);
    ///    отказ Set() или исключение — в Skipped, остальные — в UpdatedCount.
    /// 4. Перечитывание категории через Reader — UI сразу получает актуальные значения.
    /// Предупреждения Revit подавляются препроцессором и возвращаются агрегированно в SuppressedWarnings.
    /// </summary>
    public ApplyWithReloadResult Apply(UIApplication uiApp, NumberingApplyRequest request)
    {
        var sw = Stopwatch.StartNew();
        UIDocument? uiDoc = uiApp.ActiveUIDocument;
        Document? doc = uiDoc?.Document;
        DocumentStatus status = _reader.GetDocumentStatus(doc);

        if (!status.HasActiveDocument || !status.IsSupported || doc is null || status.Document is null)
        {
            sw.Stop();
            return new ApplyWithReloadResult(
                new ApplyResult(
                    Succeeded: false,
                    AbortReason: status.UnsupportedReason ?? "Нет активного документа Revit.",
                    UpdatedCount: 0,
                    UnchangedCount: 0,
                    Skipped: Array.Empty<SkippedElementInfo>(),
                    SuppressedWarnings: Array.Empty<string>(),
                    ElapsedMs: sw.ElapsedMilliseconds),
                null);
        }

        if (!string.Equals(status.Document.Key, request.ExpectedDocument.Key, StringComparison.Ordinal))
        {
            sw.Stop();
            return new ApplyWithReloadResult(
                new ApplyResult(
                    Succeeded: false,
                    AbortReason: $"Активный документ сменился на «{status.Document.Title}». Запись отменена для защиты модели.",
                    UpdatedCount: 0,
                    UnchangedCount: 0,
                    Skipped: Array.Empty<SkippedElementInfo>(),
                    SuppressedWarnings: Array.Empty<string>(),
                    ElapsedMs: sw.ElapsedMilliseconds),
                null);
        }

        RevitCategoryDefinition catDef = _categoryRegistry.GetDefinition(request.CategoryKey);
        var skipped = new List<SkippedElementInfo>();
        var writableItems = new List<(ElementWriteItem Item, Element Element, Parameter Parameter)>(request.Items.Count);
        var candidateCheckoutIds = new List<ElementId>(request.Items.Count);

        for (int i = 0; i < request.Items.Count; i++)
        {
            ElementWriteItem item = request.Items[i];
            ElementId elemId = item.ElementId.ToElementId();
            Element? elem = doc.GetElement(elemId);

            if (elem is null)
            {
                skipped.Add(new SkippedElementInfo(item.ElementId, item.ElementName, "Элемент удален из модели"));
                continue;
            }

            if (doc.IsWorkshared)
            {
                ModelUpdatesStatus updateStatus = WorksharingUtils.GetModelUpdatesStatus(doc, elemId);
                if (updateStatus is ModelUpdatesStatus.UpdatedInCentral or ModelUpdatesStatus.DeletedInCentral)
                {
                    skipped.Add(new SkippedElementInfo(
                        item.ElementId,
                        item.ElementName,
                        "Элемент устарел или удален в центральной модели (требуется синхронизация)"));
                    continue;
                }

                CheckoutStatus checkoutStatus = WorksharingUtils.GetCheckoutStatus(doc, elemId);
                if (checkoutStatus == CheckoutStatus.OwnedByOtherUser)
                {
                    string owner = GetOwnerName(doc, elemId);
                    skipped.Add(new SkippedElementInfo(
                        item.ElementId,
                        item.ElementName,
                        $"Занят другим пользователем: {owner}"));
                    continue;
                }

                candidateCheckoutIds.Add(elemId);
            }

            Parameter? param = elem.get_Parameter(catDef.TargetParameter);
            if (param is null)
            {
                skipped.Add(new SkippedElementInfo(
                    item.ElementId,
                    item.ElementName,
                    $"Параметр '{catDef.TargetParameterDisplayName}' не найден"));
                continue;
            }

            if (param.IsReadOnly)
            {
                skipped.Add(new SkippedElementInfo(
                    item.ElementId,
                    item.ElementName,
                    $"Параметр '{catDef.TargetParameterDisplayName}' доступен только для чтения"));
                continue;
            }

            writableItems.Add((item, elem, param));
        }

        if (doc.IsWorkshared && candidateCheckoutIds.Count > 0)
        {
            try
            {
                WorksharingUtils.CheckoutElements(doc, candidateCheckoutIds);
            }
            catch
            {
                // Если пакетный захват частично не удался, отфильтруем недоступные элементы ниже.
            }
        }

        int updatedCount = 0;
        int unchangedCount = 0;
        var preprocessor = new RevitFailuresPreprocessor();

        using (var tx = new Transaction(doc, "Нумерация элементов"))
        {
            FailureHandlingOptions fho = tx.GetFailureHandlingOptions();
            fho.SetFailuresPreprocessor(preprocessor);
            fho.SetClearAfterRollback(true);
            tx.SetFailureHandlingOptions(fho);

            tx.Start();

            for (int i = 0; i < writableItems.Count; i++)
            {
                var (item, elem, param) = writableItems[i];

                if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, elem.Id) == CheckoutStatus.OwnedByOtherUser)
                {
                    string owner = GetOwnerName(doc, elem.Id);
                    skipped.Add(new SkippedElementInfo(
                        item.ElementId,
                        item.ElementName,
                        $"Не удалось занять элемент (владелец: {owner})"));
                    continue;
                }

                if (param.IsReadOnly)
                {
                    skipped.Add(new SkippedElementInfo(
                        item.ElementId,
                        item.ElementName,
                        $"Параметр '{catDef.TargetParameterDisplayName}' стал недоступен для записи"));
                    continue;
                }

                string existing = param.AsString() ?? string.Empty;
                if (string.Equals(existing, item.NewValue, StringComparison.Ordinal))
                {
                    unchangedCount++;
                    continue;
                }

                try
                {
                    bool setOk = param.Set(item.NewValue);
                    if (setOk)
                    {
                        updatedCount++;
                    }
                    else
                    {
                        skipped.Add(new SkippedElementInfo(
                            item.ElementId,
                            item.ElementName,
                            "Revit отклонил запись значения параметра"));
                    }
                }
                catch (Exception ex)
                {
                    skipped.Add(new SkippedElementInfo(
                        item.ElementId,
                        item.ElementName,
                        $"Ошибка записи (возможно, ограничение группы или блокировка): {ex.Message}"));
                }
            }

            tx.Commit();
        }

        CategoryLoadResult reloaded = _reader.ReadCategory(uiApp, request.CategoryKey);
        sw.Stop();

        var applyResult = new ApplyResult(
            Succeeded: true,
            AbortReason: null,
            UpdatedCount: updatedCount,
            UnchangedCount: unchangedCount,
            Skipped: skipped,
            SuppressedWarnings: preprocessor.GetAggregatedWarnings(),
            ElapsedMs: sw.ElapsedMilliseconds);

        return new ApplyWithReloadResult(applyResult, reloaded);
    }

    /// <summary>Имя владельца элемента в worksharing-модели для сообщения о пропуске; при сбое запроса — общая формулировка.</summary>
    private static string GetOwnerName(Document doc, ElementId elemId)
    {
        try
        {
            WorksharingTooltipInfo info = WorksharingUtils.GetWorksharingTooltipInfo(doc, elemId);
            return string.IsNullOrWhiteSpace(info.Owner) ? "неизвестный пользователь" : info.Owner;
        }
        catch
        {
            return "другой пользователь";
        }
    }
}
