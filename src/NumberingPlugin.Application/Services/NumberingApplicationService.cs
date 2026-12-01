using System.Diagnostics;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Application.Services;

/// <summary>
/// Координирует сценарии работы приложения: загрузку элементов,
/// расчет предпросмотра нумерации, сохранение настроек и запись в Revit.
/// </summary>
public sealed class NumberingApplicationService
{
    private readonly ICategoryRegistry _categoryRegistry;
    private readonly IRevitDocumentGateway _documentGateway;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ITemplateParser _templateParser;
    private readonly INumberingPlanner _numberingPlanner;
    private readonly IAppLogger _logger;

    public NumberingApplicationService(
        ICategoryRegistry categoryRegistry,
        IRevitDocumentGateway documentGateway,
        ISettingsRepository settingsRepository,
        ITemplateParser templateParser,
        INumberingPlanner numberingPlanner,
        IAppLogger logger)
    {
        _categoryRegistry = categoryRegistry;
        _documentGateway = documentGateway;
        _settingsRepository = settingsRepository;
        _templateParser = templateParser;
        _numberingPlanner = numberingPlanner;
        _logger = logger;
    }

    public IReadOnlyList<CategoryDescriptor> GetCategories() => _categoryRegistry.GetAll();

    public CategoryDescriptor GetCategoryOrDefault(string? categoryKey)
    {
        var all = _categoryRegistry.GetAll();
        if (!string.IsNullOrWhiteSpace(categoryKey))
        {
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Key.Equals(categoryKey, StringComparison.OrdinalIgnoreCase))
                {
                    return all[i];
                }
            }
        }

        return all[0];
    }

    public PluginSettings LoadSettings() => _settingsRepository.Load();

    public void SaveSettings(PluginSettings settings) => _settingsRepository.Save(settings);

    public string GetTemplateForCategory(PluginSettings settings, CategoryDescriptor category)
    {
        if (settings.Categories.TryGetValue(category.Key, out var catSettings)
            && !string.IsNullOrWhiteSpace(catSettings.Template))
        {
            return catSettings.Template;
        }

        return category.DefaultTemplate;
    }

    public TemplateValidationResult ValidateTemplate(string? pattern) =>
        _templateParser.Parse(pattern);

    public Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default) =>
        _documentGateway.GetDocumentStatusAsync(ct);

    public async Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default)
    {
        var result = await _documentGateway.LoadCategoryAsync(categoryKey, ct).ConfigureAwait(false);
        _logger.Performance(
            "LoadCategory",
            result.LoadElapsedMs,
            $"Category={categoryKey}, Total={result.AllElements.Count}, Selected={result.SelectedElementIds.Count}");
        return result;
    }

    public PlanComputationResult ComputePlan(
        IReadOnlyList<ElementSnapshot> allElements,
        IReadOnlyCollection<long> selectedElementIds,
        bool showAllOverride,
        string? searchText,
        string? templateText,
        ConflictResolutionMode conflictMode,
        double rowToleranceMm,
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
                rowToleranceMm,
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
            plan = new NumberingPlan(fallbackItems, 0, visibleElements.Count, 0, 0, 0);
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

    public async Task<ApplyWithReloadResult> ApplyPlanAsync(
        DocumentIdentity expectedDocument,
        string categoryKey,
        NumberingPlan plan,
        CancellationToken ct = default)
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

        var request = new NumberingApplyRequest(expectedDocument, categoryKey, writeItems);
        var result = await _documentGateway.ApplyNumberingAsync(request, ct).ConfigureAwait(false);
        _logger.Performance(
            "ApplyNumbering",
            result.ApplyResult.ElapsedMs,
            $"Category={categoryKey}, Requested={writeItems.Count}, Updated={result.ApplyResult.UpdatedCount}, Skipped={result.ApplyResult.Skipped.Count}, Warnings={result.ApplyResult.SuppressedWarnings.Count}");
        return result;
    }
}

public sealed record PlanComputationResult(
    TemplateValidationResult TemplateValidation,
    NumberingPlan Plan,
    bool IsSelectionScopeActive,
    int BaseScopeCount,
    int VisibleCount,
    long ComputeElapsedMs);
