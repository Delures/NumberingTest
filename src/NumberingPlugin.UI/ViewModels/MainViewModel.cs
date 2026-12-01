using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.Controls;
using NumberingPlugin.UI.Models;

namespace NumberingPlugin.UI.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly NumberingApplicationService _appService;
    private readonly IDocumentEventsSource _eventsSource;
    private readonly SynchronizationContext? _uiContext;
    private readonly int _uiThreadId;
    private readonly int _debounceMs;

    private PluginSettings _settings;
    private DocumentIdentity? _currentDocument;
    private IReadOnlyList<ElementSnapshot> _allElements = Array.Empty<ElementSnapshot>();
    private HashSet<long> _allElementIds = new();
    private HashSet<long> _rawModelSelectionIds = new();
    private List<long> _selectedInCategoryIds = new();
    private NumberingPlan _currentPlan = new(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0, 0);
    private ApplyResult? _lastApplyResult;
    private CancellationTokenSource? _recomputeCts;
    private CancellationTokenSource? _loadCts;
    private bool _suppressSideEffects;
    private bool _isInitialized;

    public event EventHandler<ApplyResult>? ApplyCompleted;
    public event EventHandler<ApplyResult>? SummaryRequested;
    public event EventHandler<string>? ErrorNotification;

    public IReadOnlyList<CategoryDescriptor> Categories { get; }
    public IReadOnlyList<ConflictModeOption> ConflictModes { get; }
    public RangeObservableCollection<ElementRowViewModel> Rows { get; } = new();

    [ObservableProperty]
    private CategoryDescriptor _selectedCategory;

    [ObservableProperty]
    private string _templateText = string.Empty;

    [ObservableProperty]
    private string _templateErrorText = string.Empty;

    [ObservableProperty]
    private bool _hasTemplateErrors;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private string _rowToleranceText = "500";

    [ObservableProperty]
    private string _startNumberText = "1";

    [ObservableProperty]
    private ConflictModeOption _selectedConflictMode;

    [ObservableProperty]
    private bool _showAllOverride;

    [ObservableProperty]
    private bool _hasSelectedInModel;

    [ObservableProperty]
    private bool _isSelectionScopeActive;

    [ObservableProperty]
    private string _scopeDescription = "Охват: все элементы в таблице";

    [ObservableProperty]
    private string _documentTitle = "Нет активного документа";

    [ObservableProperty]
    private string _documentWarning = string.Empty;

    [ObservableProperty]
    private bool _hasDocumentWarning;

    [ObservableProperty]
    private bool _hasValidDocument;

    [ObservableProperty]
    private int _totalCategoryCount;

    [ObservableProperty]
    private int _visibleCount;

    [ObservableProperty]
    private int _toWriteCount;

    [ObservableProperty]
    private int _conflictCount;

    [ObservableProperty]
    private int _skippedCount;

    [ObservableProperty]
    private int _unchangedCount;

    [ObservableProperty]
    private string _statusMessage = "Готово";

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _hasLastApplySummary;

    [ObservableProperty]
    private bool _hasLastApplyWarningsOrSkips;

    [ObservableProperty]
    private string _summaryButtonText = "Сводка";

    public MainViewModel(
        NumberingApplicationService appService,
        IDocumentEventsSource eventsSource,
        int debounceMs = 120)
    {
        _appService = appService;
        _eventsSource = eventsSource;
        _debounceMs = Math.Max(0, debounceMs);
        _uiContext = SynchronizationContext.Current;
        _uiThreadId = Thread.CurrentThread.ManagedThreadId;

        Categories = _appService.GetCategories();
        ConflictModes = new[]
        {
            new ConflictModeOption(
                ConflictResolutionMode.SkipConflictingElements,
                "Пропускать конфликтующие элементы",
                "Элементы с занятым номером не перезаписываются"),
            new ConflictModeOption(
                ConflictResolutionMode.SkipOccupiedNumbers,
                "Пропускать занятые номера (автосдвиг)",
                "Счетчик автоматически перепрыгивает уже занятые значения"),
            new ConflictModeOption(
                ConflictResolutionMode.AllowDuplicates,
                "Записывать с дубликатом",
                "Перезаписывает номера даже при совпадении с элементами вне охвата")
        };

        _settings = _appService.LoadSettings();

        _suppressSideEffects = true;
        _selectedCategory = _appService.GetCategoryOrDefault(_settings.LastCategoryKey);
        _templateText = _appService.GetTemplateForCategory(_settings, _selectedCategory);
        _rowToleranceText = _settings.RowToleranceMm.ToString("0", CultureInfo.InvariantCulture);
        _startNumberText = _settings.StartNumber.ToString(CultureInfo.InvariantCulture);
        _selectedConflictMode = FindConflictOption(_settings.ConflictResolutionMode);
        _suppressSideEffects = false;

        ValidateTemplateImmediate(_templateText);

        _eventsSource.ActiveDocumentChanged += OnActiveDocumentChanged;
        _eventsSource.DocumentClosing += OnDocumentClosing;
        _eventsSource.SelectionChanged += OnSelectionChanged;
    }

    public async Task InitializeAsync()
    {
        _isInitialized = true;
        await ReloadActiveCategoryAsync();
    }

    public void PersistSettings()
    {
        UpdateSettingsFromUi();
        _appService.SaveSettings(_settings);
    }

    partial void OnSelectedCategoryChanged(CategoryDescriptor? oldValue, CategoryDescriptor newValue)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        if (oldValue is not null)
        {
            _settings.Categories[oldValue.Key] = new CategorySettings { Template = TemplateText };
        }

        _settings.LastCategoryKey = newValue.Key;

        _suppressSideEffects = true;
        TemplateText = _appService.GetTemplateForCategory(_settings, newValue);
        ShowAllOverride = false;
        _suppressSideEffects = false;

        ValidateTemplateImmediate(TemplateText);
        _appService.SaveSettings(_settings);

        if (_isInitialized)
        {
            _ = ReloadActiveCategoryAsync();
        }
    }

    partial void OnTemplateTextChanged(string value)
    {
        ValidateTemplateImmediate(value);
        if (_suppressSideEffects)
        {
            return;
        }

        _settings.Categories[SelectedCategory.Key] = new CategorySettings { Template = value };
        _appService.SaveSettings(_settings);
        ScheduleRecompute();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        ScheduleRecompute();
    }

    partial void OnRowToleranceTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        UpdateSettingsFromUi();
        _appService.SaveSettings(_settings);
        ScheduleRecompute();
    }

    partial void OnStartNumberTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        UpdateSettingsFromUi();
        _appService.SaveSettings(_settings);
        ScheduleRecompute();
    }

    partial void OnSelectedConflictModeChanged(ConflictModeOption value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        _settings.ConflictResolutionMode = value.Mode;
        _appService.SaveSettings(_settings);
        ScheduleRecompute(immediate: true);
    }

    partial void OnShowAllOverrideChanged(bool value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        ScheduleRecompute(immediate: true);
    }

    partial void OnIsBusyChanged(bool value) => NotifyCommands();
    partial void OnHasValidDocumentChanged(bool value) => NotifyCommands();
    partial void OnHasTemplateErrorsChanged(bool value) => NotifyCommands();

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await ReloadActiveCategoryAsync();
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
    }

    [RelayCommand]
    private void InsertToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        TemplateText = (TemplateText ?? string.Empty) + token;
    }

    [RelayCommand]
    private void ToggleShowAll()
    {
        ShowAllOverride = !ShowAllOverride;
    }

    private bool CanOpenSummary() => !IsBusy && _lastApplyResult is not null;

    [RelayCommand(CanExecute = nameof(CanOpenSummary))]
    private void OpenSummary()
    {
        if (_lastApplyResult is not null)
        {
            SummaryRequested?.Invoke(this, _lastApplyResult);
        }
    }

    private bool CanApply() =>
        !IsBusy
        && HasValidDocument
        && !HasTemplateErrors
        && _currentDocument is not null
        && _currentPlan.ToWriteCount > 0;

    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (_currentDocument is null || HasTemplateErrors || _currentPlan.ToWriteCount == 0)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = "Запись номеров в модель Revit...";

        try
        {
            var expectedDoc = _currentDocument;
            var categoryKey = SelectedCategory.Key;
            var result = await _appService.ApplyPlanAsync(expectedDoc, categoryKey, _currentPlan);

            if (!result.ApplyResult.Succeeded)
            {
                StatusMessage = result.ApplyResult.AbortReason ?? "Операция записи отменена.";
                ErrorNotification?.Invoke(this, StatusMessage);
                await ReloadActiveCategoryAsync();
                return;
            }

            if (result.ReloadedCategory is not null)
            {
                ApplyLoadedCategory(result.ReloadedCategory);
                await RecomputePlanNowAsync(CancellationToken.None);
            }

            ApplyResult applyRes = result.ApplyResult;
            _lastApplyResult = applyRes;
            HasLastApplySummary = true;
            HasLastApplyWarningsOrSkips = applyRes.Skipped.Count > 0 || applyRes.SuppressedWarnings.Count > 0;

            if (applyRes.Skipped.Count > 0)
            {
                SummaryButtonText = $"Сводка (пропущ.: {applyRes.Skipped.Count})";
                StatusMessage =
                    $"Готово за {applyRes.ElapsedMs} мс: обновлено {applyRes.UpdatedCount}, пропущено {applyRes.Skipped.Count}, предупреждений: {applyRes.SuppressedWarnings.Count}.";
                ApplyCompleted?.Invoke(this, applyRes);
            }
            else if (applyRes.SuppressedWarnings.Count > 0)
            {
                SummaryButtonText = $"Сводка (предупр.: {applyRes.SuppressedWarnings.Count})";
                StatusMessage =
                    $"Готово за {applyRes.ElapsedMs} мс: обновлено {applyRes.UpdatedCount} эл., подавлено предупреждений Revit: {applyRes.SuppressedWarnings.Count}.";
            }
            else
            {
                SummaryButtonText = "Сводка";
                StatusMessage =
                    $"Готово за {applyRes.ElapsedMs} мс: обновлено {applyRes.UpdatedCount} эл., пропусков и предупреждений нет.";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка при записи параметров в Revit.";
            ErrorNotification?.Invoke(this, $"Не удалось применить нумерацию: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            NotifyCommands();
        }
    }

    public async Task ReloadActiveCategoryAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _loadCts = cts;

        IsBusy = true;
        StatusMessage = $"Загрузка категории «{SelectedCategory.DisplayName}»...";

        try
        {
            var loadResult = await _appService.LoadCategoryAsync(SelectedCategory.Key, cts.Token);
            if (cts.IsCancellationRequested)
            {
                return;
            }

            ApplyLoadedCategory(loadResult);
            await RecomputePlanNowAsync(cts.Token);

            if (HasValidDocument)
            {
                StatusMessage = $"Загружено {loadResult.AllElements.Count} элементов за {loadResult.LoadElapsedMs} мс.";
            }
        }
        catch (OperationCanceledException)
        {
            // Отменено более новым запросом.
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка загрузки элементов из Revit.";
            ErrorNotification?.Invoke(this, $"Не удалось загрузить элементы: {ex.Message}");
        }
        finally
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                IsBusy = false;
            }
        }
    }

    private void ApplyLoadedCategory(CategoryLoadResult loadResult)
    {
        UpdateDocumentStatus(loadResult.DocumentStatus);

        if (!loadResult.DocumentStatus.HasActiveDocument || !loadResult.DocumentStatus.IsSupported)
        {
            ClearData();
            return;
        }

        _allElements = loadResult.AllElements;
        _allElementIds = new HashSet<long>(_allElements.Count);
        for (int i = 0; i < _allElements.Count; i++)
        {
            _allElementIds.Add(_allElements[i].Id);
        }

        _rawModelSelectionIds = new HashSet<long>(loadResult.SelectedElementIds);
        RefreshSelectedInCategory();
        TotalCategoryCount = _allElements.Count;
    }

    private void RefreshSelectedInCategory()
    {
        if (_rawModelSelectionIds.Count == 0 || _allElementIds.Count == 0)
        {
            _selectedInCategoryIds = new List<long>();
            HasSelectedInModel = false;
            return;
        }

        var list = new List<long>();
        foreach (long id in _rawModelSelectionIds)
        {
            if (_allElementIds.Contains(id))
            {
                list.Add(id);
            }
        }

        _selectedInCategoryIds = list;
        HasSelectedInModel = list.Count > 0;
    }

    private void UpdateDocumentStatus(DocumentStatus status)
    {
        _currentDocument = status.Document;
        DocumentTitle = status.Document?.Title ?? "Нет активного документа";
        HasValidDocument = status.HasActiveDocument && status.IsSupported;
        DocumentWarning = status.UnsupportedReason ?? string.Empty;
        HasDocumentWarning = !string.IsNullOrWhiteSpace(DocumentWarning);
    }

    private void ClearData()
    {
        _allElements = Array.Empty<ElementSnapshot>();
        _allElementIds = new HashSet<long>();
        _selectedInCategoryIds = new List<long>();
        _currentPlan = new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0, 0);
        Rows.ReplaceAll(Array.Empty<ElementRowViewModel>());
        TotalCategoryCount = 0;
        VisibleCount = 0;
        ToWriteCount = 0;
        ConflictCount = 0;
        SkippedCount = 0;
        UnchangedCount = 0;
        HasSelectedInModel = false;
        IsSelectionScopeActive = false;
        ScopeDescription = "Нет доступных элементов";
        _lastApplyResult = null;
        HasLastApplySummary = false;
        HasLastApplyWarningsOrSkips = false;
        SummaryButtonText = "Сводка";
        NotifyCommands();
    }

    private void ScheduleRecompute(bool immediate = false)
    {
        _recomputeCts?.Cancel();
        _recomputeCts?.Dispose();
        var cts = new CancellationTokenSource();
        _recomputeCts = cts;

        _ = DebounceAndRecomputeAsync(immediate ? 0 : _debounceMs, cts.Token);
    }

    private async Task DebounceAndRecomputeAsync(int delayMs, CancellationToken ct)
    {
        try
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, ct);
            }

            if (!ct.IsCancellationRequested)
            {
                await RecomputePlanNowAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Ожидаемая отмена при новом вводе пользователя.
        }
    }

    private async Task RecomputePlanNowAsync(CancellationToken ct)
    {
        var allElements = _allElements;
        var selectedIds = _selectedInCategoryIds.ToArray();
        bool showAll = ShowAllOverride;
        string search = SearchText;
        string template = TemplateText;
        var conflictMode = SelectedConflictMode.Mode;
        double tolerance = ParseToleranceOrDefault(RowToleranceText, 500.0);
        int startNumber = ParseStartNumberOrDefault(StartNumberText, 1);

        var (computation, rowVms) = await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var calc = _appService.ComputePlan(
                allElements,
                selectedIds,
                showAll,
                search,
                template,
                conflictMode,
                tolerance,
                startNumber);

            ct.ThrowIfCancellationRequested();
            var rows = new List<ElementRowViewModel>(calc.Plan.Items.Count);
            for (int i = 0; i < calc.Plan.Items.Count; i++)
            {
                rows.Add(new ElementRowViewModel(calc.Plan.Items[i]));
            }

            return (calc, rows);
        }, ct);

        if (ct.IsCancellationRequested)
        {
            return;
        }

        _currentPlan = computation.Plan;
        Rows.ReplaceAll(rowVms);

        VisibleCount = computation.VisibleCount;
        ToWriteCount = computation.Plan.ToWriteCount;
        ConflictCount = computation.Plan.ConflictCount;
        SkippedCount = computation.Plan.SkippedCount;
        UnchangedCount = computation.Plan.UnchangedCount;
        IsSelectionScopeActive = computation.IsSelectionScopeActive;

        if (computation.IsSelectionScopeActive)
        {
            ScopeDescription = $"Охват: выбрано в модели ({computation.BaseScopeCount} из {allElements.Count})";
        }
        else if (HasSelectedInModel && ShowAllOverride)
        {
            ScopeDescription = $"Охват: видимые в таблице ({computation.VisibleCount} из {allElements.Count}, выделение сброшено)";
        }
        else
        {
            ScopeDescription = $"Охват: видимые в таблице ({computation.VisibleCount} из {allElements.Count})";
        }

        NotifyCommands();
    }

    private void ValidateTemplateImmediate(string? template)
    {
        var validation = _appService.ValidateTemplate(template);
        HasTemplateErrors = !validation.IsValid;
        TemplateErrorText = validation.IsValid ? string.Empty : string.Join(" ", validation.Errors);
    }

    private void UpdateSettingsFromUi()
    {
        _settings.LastCategoryKey = SelectedCategory.Key;
        _settings.ConflictResolutionMode = SelectedConflictMode.Mode;
        _settings.RowToleranceMm = ParseToleranceOrDefault(RowToleranceText, _settings.RowToleranceMm);
        _settings.StartNumber = ParseStartNumberOrDefault(StartNumberText, _settings.StartNumber);
        _settings.Categories[SelectedCategory.Key] = new CategorySettings { Template = TemplateText };
    }

    private ConflictModeOption FindConflictOption(ConflictResolutionMode mode)
    {
        for (int i = 0; i < ConflictModes.Count; i++)
        {
            if (ConflictModes[i].Mode == mode)
            {
                return ConflictModes[i];
            }
        }

        return ConflictModes[0];
    }

    private static double ParseToleranceOrDefault(string? raw, double fallback)
    {
        if (double.TryParse(raw?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            && parsed >= 0)
        {
            return parsed;
        }

        return fallback;
    }

    private static int ParseStartNumberOrDefault(string? raw, int fallback)
    {
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= 1)
        {
            return parsed;
        }

        return fallback;
    }

    private void NotifyCommands()
    {
        ApplyCommand.NotifyCanExecuteChanged();
        OpenSummaryCommand.NotifyCanExecuteChanged();
    }

    private void OnActiveDocumentChanged(object? sender, DocumentStatus status)
    {
        PostToUi(() =>
        {
            bool documentSwitched = _currentDocument?.Key != status.Document?.Key;
            UpdateDocumentStatus(status);

            if (!status.HasActiveDocument || !status.IsSupported)
            {
                ClearData();
                StatusMessage = status.UnsupportedReason ?? "Нет активного документа.";
                return;
            }

            if (documentSwitched)
            {
                _suppressSideEffects = true;
                ShowAllOverride = false;
                _suppressSideEffects = false;
                _ = ReloadActiveCategoryAsync();
            }
        });
    }

    private void OnDocumentClosing(object? sender, DocumentIdentity closingDoc)
    {
        PostToUi(() =>
        {
            if (_currentDocument?.Key == closingDoc.Key)
            {
                _currentDocument = null;
                UpdateDocumentStatus(new DocumentStatus(false, false, "Документ закрывается...", null));
                ClearData();
                StatusMessage = "Активный документ закрыт.";
            }
        });
    }

    private void OnSelectionChanged(object? sender, IReadOnlyCollection<long> selectedIds)
    {
        PostToUi(() =>
        {
            if (!HasValidDocument || !_isInitialized)
            {
                return;
            }

            _rawModelSelectionIds = new HashSet<long>(selectedIds);
            RefreshSelectedInCategory();

            if (_selectedInCategoryIds.Count > 0 && ShowAllOverride)
            {
                _suppressSideEffects = true;
                ShowAllOverride = false;
                _suppressSideEffects = false;
            }

            ScheduleRecompute(immediate: true);
        });
    }

    private void PostToUi(Action action)
    {
        if (_uiContext is null || Thread.CurrentThread.ManagedThreadId == _uiThreadId)
        {
            action();
        }
        else
        {
            _uiContext.Post(_ => action(), null);
        }
    }

    public void Dispose()
    {
        _eventsSource.ActiveDocumentChanged -= OnActiveDocumentChanged;
        _eventsSource.DocumentClosing -= OnDocumentClosing;
        _eventsSource.SelectionChanged -= OnSelectionChanged;

        _recomputeCts?.Cancel();
        _recomputeCts?.Dispose();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
