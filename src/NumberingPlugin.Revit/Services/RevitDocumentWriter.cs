using System.Diagnostics;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using NumberingPlugin.Application;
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
    /// Основной сценарий записи: проверка целевого документа, пре-фильтр с пакетным checkout в worksharing,
    /// запись в единой транзакции с подавлением предупреждений и перечитывание категории.
    /// </summary>
    public ApplyWithReloadResult Apply(UIApplication uiApp, NumberingApplyRequest request, IProgress<NumberingProgress>? progress = null)
    {
        var sw = Stopwatch.StartNew();
        Document? doc = uiApp.ActiveUIDocument?.Document;

        if (!TryValidateTargetDocument(doc, request.ExpectedDocument, sw, out var abortResult))
        {
            return abortResult!;
        }

        RevitCategoryDefinition catDef = _categoryRegistry.GetDefinition(request.CategoryKey);
        var skipped = new List<SkippedElementInfo>();
        List<WritableElement> writableItems = PrepareWritableItems(doc!, catDef, request.Items, skipped);
        TransactionWriteSummary summary = ExecuteWriteTransaction(doc!, catDef, writableItems, skipped, progress);
        CategoryLoadResult reloaded = _reader.ReadCategory(uiApp, request.CategoryKey);

        sw.Stop();
        var applyResult = new ApplyResult(
            Succeeded: true,
            AbortReason: null,
            UpdatedCount: summary.UpdatedCount,
            UnchangedCount: summary.UnchangedCount,
            Skipped: skipped,
            SuppressedWarnings: summary.SuppressedWarnings,
            ElapsedMs: sw.ElapsedMilliseconds);

        return new ApplyWithReloadResult(applyResult, reloaded);
    }

    /// <summary>Проверяет наличие, пригодность и неизменность активного документа относительно ожидаемого.</summary>
    private bool TryValidateTargetDocument(
        Document? doc,
        DocumentIdentity expectedDocument,
        Stopwatch sw,
        out ApplyWithReloadResult? abortResult)
    {
        DocumentStatus status = _reader.GetDocumentStatus(doc);

        if (!status.HasActiveDocument || !status.IsSupported || doc is null || status.Document is null)
        {
            abortResult = CreateAbortedResult(
                status.UnsupportedReason ?? "Нет активного документа Revit.",
                sw);
            return false;
        }

        if (!string.Equals(status.Document.Key, expectedDocument.Key, StringComparison.Ordinal))
        {
            abortResult = CreateAbortedResult(
                $"Активный документ сменился на «{status.Document.Title}». Запись отменена для защиты модели.",
                sw);
            return false;
        }

        abortResult = null;
        return true;
    }

    /// <summary>Создает неуспешный результат записи с указанной причиной прерывания.</summary>
    private static ApplyWithReloadResult CreateAbortedResult(string abortReason, Stopwatch sw)
    {
        sw.Stop();
        return new ApplyWithReloadResult(
            new ApplyResult(
                Succeeded: false,
                AbortReason: abortReason,
                UpdatedCount: 0,
                UnchangedCount: 0,
                Skipped: Array.Empty<SkippedElementInfo>(),
                SuppressedWarnings: Array.Empty<string>(),
                ElapsedMs: sw.ElapsedMilliseconds),
            null);
    }

    /// <summary>
    /// Фильтрует элементы до старта транзакции (удаление, worksharing, наличие и доступность параметра)
    /// и выполняет пакетный <c>CheckoutElements</c> в worksharing-моделях.
    /// </summary>
    private static List<WritableElement> PrepareWritableItems(
        Document doc,
        RevitCategoryDefinition catDef,
        IReadOnlyList<ElementWriteItem> items,
        List<SkippedElementInfo> skipped)
    {
        var writableItems = new List<WritableElement>(items.Count);
        var candidateCheckoutIds = new List<ElementId>(items.Count);

        for (int i = 0; i < items.Count; i++)
        {
            ElementWriteItem item = items[i];
            ElementId elemId = item.ElementId.ToElementId();
            Element? elem = doc.GetElement(elemId);

            if (elem is null)
            {
                skipped.Add(new SkippedElementInfo(item.ElementId, item.ElementName, "Элемент удален из модели"));
                continue;
            }

            if (doc.IsWorkshared)
            {
                if (!TryValidateWorksharingPreWrite(doc, elemId, item, skipped))
                {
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

            writableItems.Add(new WritableElement(item, elem, param));
        }

        TryBatchCheckout(doc, candidateCheckoutIds);
        return writableItems;
    }

    /// <summary>Проверяет актуальность и незанятость элемента в worksharing-модели до захвата.</summary>
    private static bool TryValidateWorksharingPreWrite(
        Document doc,
        ElementId elemId,
        ElementWriteItem item,
        List<SkippedElementInfo> skipped)
    {
        ModelUpdatesStatus updateStatus = WorksharingUtils.GetModelUpdatesStatus(doc, elemId);
        if (updateStatus is ModelUpdatesStatus.UpdatedInCentral or ModelUpdatesStatus.DeletedInCentral)
        {
            skipped.Add(new SkippedElementInfo(
                item.ElementId,
                item.ElementName,
                "Элемент устарел или удален в центральной модели (требуется синхронизация)"));
            return false;
        }

        if (WorksharingUtils.GetCheckoutStatus(doc, elemId) == CheckoutStatus.OwnedByOtherUser)
        {
            string owner = GetOwnerName(doc, elemId);
            skipped.Add(new SkippedElementInfo(
                item.ElementId,
                item.ElementName,
                $"Занят другим пользователем: {owner}"));
            return false;
        }

        return true;
    }

    /// <summary>Выполняет пакетный захват элементов в worksharing-модели (частичные ошибки фильтруются перед записью).</summary>
    private static void TryBatchCheckout(Document doc, List<ElementId> candidateCheckoutIds)
    {
        if (!doc.IsWorkshared || candidateCheckoutIds.Count == 0)
        {
            return;
        }

        try
        {
            WorksharingUtils.CheckoutElements(doc, candidateCheckoutIds);
        }
        catch
        {
            // Если пакетный захват частично не удался, отфильтруем недоступные элементы перед записью.
        }
    }

    /// <summary>Записывает подготовленные элементы в одной транзакции Revit с подавлением предупреждений.</summary>
    private static TransactionWriteSummary ExecuteWriteTransaction(
        Document doc,
        RevitCategoryDefinition catDef,
        List<WritableElement> writableItems,
        List<SkippedElementInfo> skipped,
        IProgress<NumberingProgress>? progress)
    {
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
                TryWriteElementParameter(
                    doc,
                    catDef,
                    writableItems[i],
                    skipped,
                    ref updatedCount,
                    ref unchangedCount);

                progress?.Report(new NumberingProgress(NumberingStage.Writing, i + 1, writableItems.Count));
            }

            // Финальный Commit (регенерация модели) может занять заметное время, но поэлементного
            // прогресса здесь уже нет — UI переключается на недетерминированный индикатор.
            progress?.Report(new NumberingProgress(
                NumberingStage.ApplyingTransaction,
                writableItems.Count,
                writableItems.Count));

            tx.Commit();
        }

        return new TransactionWriteSummary(updatedCount, unchangedCount, preprocessor.GetAggregatedWarnings());
    }

    /// <summary>Повторно проверяет доступность элемента и записывает новое значение целевого параметра.</summary>
    private static void TryWriteElementParameter(
        Document doc,
        RevitCategoryDefinition catDef,
        WritableElement candidate,
        List<SkippedElementInfo> skipped,
        ref int updatedCount,
        ref int unchangedCount)
    {
        var (item, elem, param) = candidate;

        if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, elem.Id) == CheckoutStatus.OwnedByOtherUser)
        {
            string owner = GetOwnerName(doc, elem.Id);
            skipped.Add(new SkippedElementInfo(
                item.ElementId,
                item.ElementName,
                $"Не удалось занять элемент (владелец: {owner})"));
            return;
        }

        if (param.IsReadOnly)
        {
            skipped.Add(new SkippedElementInfo(
                item.ElementId,
                item.ElementName,
                $"Параметр '{catDef.TargetParameterDisplayName}' стал недоступен для записи"));
            return;
        }

        string existing = param.AsString() ?? string.Empty;
        if (string.Equals(existing, item.NewValue, StringComparison.Ordinal))
        {
            unchangedCount++;
            return;
        }

        try
        {
            if (param.Set(item.NewValue))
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

    /// <summary>Подготовленный к записи элемент и ссылка на его целевой параметр.</summary>
    private readonly record struct WritableElement(ElementWriteItem Item, Element Element, Parameter Parameter);

    /// <summary>Итоговые счетчики и подавленные предупреждения выполненной транзакции записи.</summary>
    private readonly record struct TransactionWriteSummary(
        int UpdatedCount,
        int UnchangedCount,
        IReadOnlyList<string> SuppressedWarnings);
}
