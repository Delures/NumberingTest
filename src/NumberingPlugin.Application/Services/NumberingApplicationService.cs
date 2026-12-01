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
    private readonly IViewportPreviewBuilder _viewportPreviewBuilder;
    private readonly IViewportPreviewService _viewportPreviewService;
    private readonly IAppLogger _logger;

    /// <summary>Создает сервис со всеми портовыми зависимостями (инжектируются composition root'ом).</summary>
    public NumberingApplicationService(
        ICategoryRegistry categoryRegistry,
        IRevitDocumentGateway documentGateway,
        ISettingsRepository settingsRepository,
        ITemplateParser templateParser,
        INumberingPlanner numberingPlanner,
        IViewportPreviewBuilder viewportPreviewBuilder,
        IViewportPreviewService viewportPreviewService,
        IAppLogger logger)
    {
        _categoryRegistry = categoryRegistry;
        _documentGateway = documentGateway;
        _settingsRepository = settingsRepository;
        _templateParser = templateParser;
        _numberingPlanner = numberingPlanner;
        _viewportPreviewBuilder = viewportPreviewBuilder;
        _viewportPreviewService = viewportPreviewService;
        _logger = logger;
    }

    /// <summary>Все поддерживаемые категории нумерации в порядке отображения (для заполнения селектора в UI).</summary>
    public IReadOnlyList<CategoryDescriptor> GetCategories() => _categoryRegistry.GetAll();

    /// <summary>
    /// Категория по ключу (без учета регистра). При пустом или неизвестном ключе возвращает
    /// первую категорию из реестра — UI всегда получает валидный выбор.
    /// </summary>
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

    /// <summary>Загружает настройки из персистентного хранилища (JSON в профиле пользователя).</summary>
    public PluginSettings LoadSettings() => _settingsRepository.Load();

    /// <summary>Сохраняет настройки в персистентное хранилище.</summary>
    public void SaveSettings(PluginSettings settings) => _settingsRepository.Save(settings);

    /// <summary>
    /// Действующий шаблон нумерации для категории: сохраненный пользовательский шаблон,
    /// а при его отсутствии — <see cref="CategoryDescriptor.DefaultTemplate"/> категории.
    /// </summary>
    public string GetTemplateForCategory(PluginSettings settings, CategoryDescriptor category)
    {
        if (settings.Categories.TryGetValue(category.Key, out var catSettings)
            && !string.IsNullOrWhiteSpace(catSettings.Template))
        {
            return catSettings.Template;
        }

        return category.DefaultTemplate;
    }

    /// <summary>Проверяет строку шаблона без расчета плана — для быстрого показа ошибок в UI.</summary>
    public TemplateValidationResult ValidateTemplate(string? pattern) =>
        _templateParser.Parse(pattern);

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
    /// <param name="allElements">Снапшоты всех элементов категории (полные данные для нумерации).</param>
    /// <param name="selectedElementIds">Id элементов, выделенных в модели; непустой набор включает режим «только выделение».</param>
    /// <param name="showAllOverride">true — принудительно нумеровать все элементы, игнорируя выделение.</param>
    /// <param name="searchText">Строка поиска; null или пустая — без фильтрации.</param>
    /// <param name="templateText">Сырой шаблон нумерации, например «{Level}-{N:000}».</param>
    /// <param name="conflictMode">Режим разрешения конфликтов с уже занятыми номерами.</param>
    /// <param name="rowToleranceMm">Допуск кластеризации элементов в полосу ряда, мм.</param>
    /// <param name="startNumber">Стартовое значение счетчика на каждом уровне.</param>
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
    /// <param name="expectedDocument">Документ, для которого рассчитан план; если пользователь успел переключить документ, адаптер прервет запись.</param>
    /// <param name="categoryKey">Ключ категории — по нему адаптер определяет целевой параметр записи.</param>
    /// <param name="plan">Рассчитанный план нумерации.</param>
    /// <param name="ct">Токен отмены операции.</param>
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

    /// <summary>
    /// Строит 2D-сцену предпросмотра полос рядов, маршрута нумерации и маркеров для текущего плана
    /// и фиксирует [PERF]-замер построения. Вычисления не зависят от Revit API и безопасны в фоновом потоке.
    /// </summary>
    /// <param name="plan">Рассчитанный план нумерации.</param>
    /// <param name="rowToleranceMm">Высота полосы ряда в миллиметрах.</param>
    /// <returns>Готовая сцена предпросмотра с учетом бюджета сегментов.</returns>
    public ViewportPreviewScene BuildViewportPreview(NumberingPlan plan, double rowToleranceMm)
    {
        var sw = Stopwatch.StartNew();
        var scene = _viewportPreviewBuilder.Build(plan, rowToleranceMm);
        sw.Stop();
        _logger.Performance(
            "BuildViewportPreview",
            sw.ElapsedMilliseconds,
            $"Layers={scene.Layers.Count}, Segments={scene.TotalSegments}, Simplified={scene.IsSimplified}");
        return scene;
    }

    /// <summary>Передает сцену предпросмотра в порт вьюпорта и запрашивает перерисовку видов.</summary>
    /// <param name="document">Документ, для которого построена сцена.</param>
    /// <param name="scene">Сцена предпросмотра.</param>
    /// <param name="ct">Токен отмены операции.</param>
    public Task UpdateViewportPreviewAsync(
        DocumentIdentity document,
        ViewportPreviewScene scene,
        CancellationToken ct = default) =>
        _viewportPreviewService.UpdatePreviewAsync(document, scene, ct);

    /// <summary>Сбрасывает предпросмотр во вьюпорте (при отключении сетки, скрытии окна или закрытии документа).</summary>
    /// <param name="ct">Токен отмены операции.</param>
    public Task ClearViewportPreviewAsync(CancellationToken ct = default) =>
        _viewportPreviewService.ClearPreviewAsync(ct);
}