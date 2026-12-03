using System.Diagnostics;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Application.Services;

/// <summary>
/// Координирует основной цикл нумерации элементов: чтение документа и категории через шлюз,
/// расчет плана нумерации с фильтрацией и запись изменений обратно в Revit.
/// </summary>
public sealed class NumberingApplicationService
{
    private readonly IRevitDocumentGateway _documentGateway;
    private readonly ITemplateParser _templateParser;
    private readonly INumberingPlanner _numberingPlanner;
    private readonly IAppLogger _logger;

    /// <summary>Создает сервис нумерации с зависимостями чтения/записи документа, парсера, планировщика и логгера.</summary>
    public NumberingApplicationService(
        IRevitDocumentGateway documentGateway,
        ITemplateParser templateParser,
        INumberingPlanner numberingPlanner,
        IAppLogger logger)
    {
        _documentGateway = documentGateway;
        _templateParser = templateParser;
        _numberingPlanner = numberingPlanner;
        _logger = logger;
    }

    /// <summary>Проксирует запрос состояния активного документа (наличие и пригодность для нумерации) в шлюз.</summary>
    public Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default) =>
        _documentGateway.GetDocumentStatusAsync(ct);

    /// <summary>
    /// Загружает категорию через шлюз (чтение выполняется в основном потоке Revit)
    /// и фиксирует [PERF]-замер длительности.
    /// </summary>
    public async Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default)
    {
        var result = await _documentGateway.LoadCategoryAsync(categoryKey, ct).ConfigureAwait(false);
        _logger.Performance(
            "LoadCategory",
            result.LoadElapsedMs,
            $"Category={categoryKey}, Total={result.AllElements.Count}, Selected={result.SelectedElementIds.Count}");
        return result;
    }

    /// <summary>
    /// Рассчитывает план нумерации для предпросмотра: определяет охват (выделение в модели или вся категория),
    /// применяет поисковый фильтр, валидирует шаблон и строит план. Не обращается к Revit API,
    /// поэтому может вызываться на каждое изменение ввода (в UI — с дебаунсом).
    /// При невалидном шаблоне строит запасной план с пустыми значениями и статусом Unchanged —
    /// таблица продолжает показывать элементы, а ошибки шаблона UI отображает отдельно.
    /// </summary>
    public PlanComputationResult ComputePlan(
        IReadOnlyList<ElementSnapshot> allElements,
        IReadOnlyCollection<long> selectedElementIds,
        bool showAllOverride,
        string? searchText,
        string? templateText,
        ConflictResolutionMode conflictMode,
        double columnWidthMm,
        double rowHeightMm,
        int startNumber)
    {
        var sw = Stopwatch.StartNew();

        bool isSelectionScopeActive = selectedElementIds.Count > 0 && !showAllOverride;
        IReadOnlyList<ElementSnapshot> baseScope;
        if (isSelectionScopeActive)
        {
            var selectedSet = selectedElementIds as HashSet<long> ?? new HashSet<long>(selectedElementIds);
            var selectedList = new List<ElementSnapshot>(selectedSet.Count);
            for (int i = 0; i < allElements.Count; i++)
            {
                if (selectedSet.Contains(allElements[i].Id))
                {
                    selectedList.Add(allElements[i]);
                }
            }
            baseScope = selectedList;
        }
        else
        {
            baseScope = allElements;
        }

        var visibleElements = ElementSearchFilter.Filter(baseScope, searchText);
        var validation = _templateParser.Parse(templateText);

        NumberingPlan plan;
        if (validation.IsValid && validation.Template is not null)
        {
            plan = _numberingPlanner.BuildPlan(
                allElements,
                visibleElements,
                validation.Template,
                conflictMode,
                columnWidthMm,
                rowHeightMm,
                startNumber);
        }
        else
        {
            var fallbackItems = new List<PlannedElementNumber>(visibleElements.Count);
            for (int i = 0; i < visibleElements.Count; i++)
            {
                fallbackItems.Add(new PlannedElementNumber(
                    visibleElements[i],
                    string.Empty,
                    PlannedElementStatus.Unchanged,
                    false,
                    Array.Empty<long>()));
            }
            plan = new NumberingPlan(fallbackItems, 0, visibleElements.Count, 0, 0);
        }

        sw.Stop();
        _logger.Performance(
            "ComputePlan",
            sw.ElapsedMilliseconds,
            $"Total={allElements.Count}, BaseScope={baseScope.Count}, Visible={visibleElements.Count}, SelectionScope={isSelectionScopeActive}");

        return new PlanComputationResult(
            validation,
            plan,
            isSelectionScopeActive,
            baseScope.Count,
            visibleElements.Count,
            sw.ElapsedMilliseconds);
    }

    /// <summary>
    /// Записывает план в модель: отбирает элементы, требующие записи
    /// (<see cref="PlannedElementNumber.ShouldWrite"/>), отправляет их одним запросом через шлюз
    /// и фиксирует [PERF]-замер транзакции.
    /// </summary>
    public Task<ApplyWithReloadResult> ApplyPlanAsync(
        DocumentIdentity expectedDocument,
        string categoryKey,
        NumberingPlan plan,
        CancellationToken ct = default,
        IProgress<NumberingProgress>? progress = null)
    {
        var writeItems = new List<ElementWriteItem>(plan.ToWriteCount);
        for (int i = 0; i < plan.Items.Count; i++)
        {
            var item = plan.Items[i];
            if (item.ShouldWrite)
            {
                writeItems.Add(new ElementWriteItem(item.Element.Id, item.Element.Name, item.PlannedValue));
            }
        }

        progress?.Report(new NumberingProgress(NumberingStage.Writing, 0, writeItems.Count));

        var request = new NumberingApplyRequest(expectedDocument, categoryKey, writeItems);
        return ApplyPlanCoreAsync(request, categoryKey, writeItems.Count, ct, progress);
    }

    private async Task<ApplyWithReloadResult> ApplyPlanCoreAsync(
        NumberingApplyRequest request,
        string categoryKey,
        int requestedCount,
        CancellationToken ct,
        IProgress<NumberingProgress>? progress)
    {
        var result = await _documentGateway.ApplyNumberingAsync(request, ct, progress).ConfigureAwait(false);
        progress?.Report(new NumberingProgress(NumberingStage.Completed, requestedCount, requestedCount));
        _logger.Performance(
            "ApplyNumbering",
            result.ApplyResult.ElapsedMs,
            $"Category={categoryKey}, Requested={requestedCount}, Updated={result.ApplyResult.UpdatedCount}, Skipped={result.ApplyResult.Skipped.Count}, Warnings={result.ApplyResult.SuppressedWarnings.Count}");
        return result;
    }
}
