using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NumberingPlugin.Application;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.Controls;
using NumberingPlugin.UI.Infrastructure;
using NumberingPlugin.UI.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Координирующий ViewModel главного окна: связывает sub-ViewModel документа, настроек,
/// предпросмотра вьюпорта и сводки с таблицей элементов, асинхронным дебаунс-пересчетом
/// и событиями Revit.
/// </summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    private readonly NumberingApplicationService _appService;
    private readonly IDocumentEventsSource _eventsSource;
    private readonly UiThreadDispatcher _dispatcher = new();
    private readonly DebouncedAsyncRunner _recomputeRunner = new();
    private readonly DebouncedAsyncRunner _loadRunner = new();
    private readonly SelectionScopeTracker _scopeTracker = new();
    private readonly int _debounceMs;
    private readonly int _modelDebounceMs = 350;

    private NumberingPlan _currentPlan = new(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);
    private bool _isInitialized;
    private bool _isPlanCurrent;
    private int _recomputeVersion;
    private CancellationTokenSource? _writeCts;

    /// <summary>Запись в Revit завершена с пропусками — окно (MainWindow) автоматически показывает сводку.</summary>
    public event EventHandler<ApplyResult>? ApplyCompleted;

    /// <summary>Пользователь запросил сводку кнопкой — окно показывает ApplySummaryWindow.</summary>
    public event EventHandler<ApplyResult>? SummaryRequested;

    /// <summary>Сообщение об ошибке для показа пользователю (MessageBox в MainWindow).</summary>
    public event EventHandler<string>? ErrorNotification;

    /// <summary>Состояние активного документа Revit.</summary>
    public DocumentStatusViewModel Document { get; } = new();

    /// <summary>Настройки нумерации, валидация шаблона и поиск.</summary>
    public NumberingSettingsViewModel Settings { get; }

    /// <summary>Состояние предпросмотра сетки во вьюпорте Revit.</summary>
    public ViewportPreviewViewModel ViewportPreview { get; }

    /// <summary>Состояние кнопки «Сводка» и результата последнего применения.</summary>
    public ApplySummaryStateViewModel ApplySummary { get; }

    /// <summary>Строки таблицы элементов; заменяются пакетно при каждом пересчете плана.</summary>
    public RangeObservableCollection<ElementRowViewModel> Rows { get; } = new();

    /// <summary>true — в выделении Revit есть элементы текущей категории (управляет видимостью кнопки сброса охвата).</summary>
    [ObservableProperty]
    private bool _hasSelectedInModel;

    /// <summary>true — план посчитан для охвата «выделенные в модели».</summary>
    [ObservableProperty]
    private bool _isSelectionScopeActive;

    /// <summary>Текстовое описание текущего охвата для шапки таблицы.</summary>
    [ObservableProperty]
    private string _scopeDescription = "Охват: все элементы в таблице";

    /// <summary>Всего элементов категории в модели.</summary>
    [ObservableProperty]
    private int _totalCategoryCount;

    /// <summary>Видимо элементов после фильтра/поиска.</summary>
    [ObservableProperty]
    private int _visibleCount;

    /// <summary>Будет записано (план ToWriteCount).</summary>
    [ObservableProperty]
    private int _toWriteCount;

    /// <summary>Конфликтов номеров в плане.</summary>
    [ObservableProperty]
    private int _conflictCount;

    /// <summary>Пропущено элементов в плане.</summary>
    [ObservableProperty]
    private int _skippedCount;

    /// <summary>Не требует изменения (номер уже верный).</summary>
    [ObservableProperty]
    private int _unchangedCount;

    /// <summary>Текст в строке состояния.</summary>
    [ObservableProperty]
    private string _statusMessage = "Готово";

    /// <summary>Идет фоновая операция (загрузка/запись); блокирует команды.</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Идет пересчет плана (таблица показывает последний удачный план).</summary>
    [ObservableProperty]
    private bool _isRecomputing;

    /// <summary>true — видна панель прогресса записи.</summary>
    [ObservableProperty]
    private bool _isProgressVisible;

    /// <summary>Обработано элементов на текущем этапе записи.</summary>
    [ObservableProperty]
    private int _progressValue;

    /// <summary>Всего элементов на текущем этапе записи.</summary>
    [ObservableProperty]
    private int _progressMax = 1;

    /// <summary>true — прогресс недетерминирован (идёт финальный Commit транзакции, поэлементного прогресса нет).</summary>
    [ObservableProperty]
    private bool _isProgressIndeterminate;

    /// <summary>Инициализирует координирующий ViewModel и подписывается на события Revit и дочерних ViewModel.</summary>
    public MainViewModel(
        NumberingApplicationService appService,
        NumberingSettingsService settingsService,
        ViewportPreviewApplicationService previewService,
        IDocumentEventsSource eventsSource,
        int debounceMs = 120)
    {
        _appService = appService;
        _eventsSource = eventsSource;
        _debounceMs = Math.Max(0, debounceMs);

        Settings = new NumberingSettingsViewModel(settingsService);
        ViewportPreview = new ViewportPreviewViewModel(previewService);
        ApplySummary = new ApplySummaryStateViewModel(() => IsBusy);

        Settings.CategoryChanged += OnSettingsCategoryChanged;
        Settings.RecomputeRequested += OnSettingsRecomputeRequested;
        Settings.TemplateValidationChanged += OnSettingsTemplateValidationChanged;
        ViewportPreview.PreviewEnabledRequested += OnPreviewEnabledRequested;
        ApplySummary.SummaryRequested += OnSummaryRequestedForward;
        Document.PropertyChanged += OnDocumentPropertyChanged;

        _eventsSource.ActiveDocumentChanged += OnActiveDocumentChanged;
        _eventsSource.DocumentClosing += OnDocumentClosing;
        _eventsSource.DocumentChanged += OnDocumentChanged;
        _eventsSource.SelectionChanged += OnSelectionChanged;
    }

    /// <summary>Первая загрузка активной категории; вызывается один раз из MainWindow.Loaded.</summary>
    public async Task InitializeAsync()
    {
        _isInitialized = true;
        await ReloadActiveCategoryAsync();
    }

    /// <summary>Переносит текущие значения UI в настройки и сохраняет их; вызывается при закрытии окна.</summary>
    public void PersistSettings() => Settings.Persist();

    /// <summary>Уведомляет ViewModel о скрытии немодального окна и очищает временный предпросмотр во вьюпорте.</summary>
    public void OnWindowHidden() => ViewportPreview.OnWindowHidden();

    /// <summary>Восстанавливает признак видимости окна при повторной активации (после <see cref="OnWindowHidden"/>).</summary>
    public void OnWindowShown() => ViewportPreview.OnWindowShown();

    /// <summary>Загружает элементы активной категории из Revit и пересчитывает план.</summary>
    public async Task ReloadActiveCategoryAsync()
    {
        IsBusy = true;
        StatusMessage = $"Загрузка категории «{Settings.SelectedCategory.DisplayName}»...";

        await _loadRunner.RunAsync(
            LoadCategoryAndRecomputeAsync,
            delayMs: 0,
            onFinishedIfLatest: () => IsBusy = false);
    }

    /// <summary>Читает категорию из Revit и пересчитывает план — общий код для ручной загрузки и автопересчёта по DocumentChanged.</summary>
    private async Task LoadCategoryAndRecomputeAsync(CancellationToken ct)
    {
        try
        {
            var loadResult = await _appService.LoadCategoryAsync(Settings.SelectedCategory.Key, ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            ApplyLoadedCategory(loadResult);
            await RecomputePlanNowAsync(ct);

            if (Document.HasValidDocument)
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
    }

    partial void OnIsBusyChanged(bool value) => NotifyCommands();

    partial void OnIsRecomputingChanged(bool value) => NotifyCommands();

    [RelayCommand]
    private Task RefreshAsync() => ReloadActiveCategoryAsync();

    private bool CanApply() =>
        !IsBusy
        && !IsRecomputing
        && _isPlanCurrent
        && Document.HasValidDocument
        && !Settings.HasTemplateErrors
        && Document.CurrentDocument is not null
        && _currentPlan.ToWriteCount > 0;

    /// <summary>Записывает текущий план в Revit и обновляет таблицу и сводку по факту записи.</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (Document.CurrentDocument is null || Settings.HasTemplateErrors || !_isPlanCurrent || _currentPlan.ToWriteCount == 0)
        {
            return;
        }

        IsBusy = true;
        IsProgressVisible = true;
        IsProgressIndeterminate = false;
        ProgressValue = 0;
        ProgressMax = Math.Max(1, _currentPlan.ToWriteCount);
        StatusMessage = "Запись номеров в модель Revit...";

        _writeCts = new CancellationTokenSource();
        var progress = new Progress<NumberingProgress>(OnProgress);

        try
        {
            var result = await _appService.ApplyPlanAsync(
                Document.CurrentDocument,
                Settings.SelectedCategory.Key,
                _currentPlan,
                _writeCts.Token,
                progress);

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

            StatusMessage = ApplySummary.RecordResult(result.ApplyResult, out bool shouldAutoOpenSummary);
            if (shouldAutoOpenSummary)
            {
                ApplyCompleted?.Invoke(this, result.ApplyResult);
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "Запись отменена.";
        }
        catch (Exception ex)
        {
            StatusMessage = "Ошибка при записи параметров в Revit.";
            ErrorNotification?.Invoke(this, $"Не удалось применить нумерацию: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            IsProgressVisible = false;
            IsProgressIndeterminate = false;
            _writeCts?.Dispose();
            _writeCts = null;
            NotifyCommands();
        }
    }

    private bool CanCancelWrite() => IsProgressVisible;

    [RelayCommand(CanExecute = nameof(CanCancelWrite))]
    private void CancelWrite() => _writeCts?.Cancel();

    private void OnProgress(NumberingProgress p)
    {
        // Финальный Commit транзакции: поэлементного прогресса нет, показываем неопределённый индикатор.
        if (p.Stage == NumberingStage.ApplyingTransaction)
        {
            ProgressMax = Math.Max(1, p.TotalCount);
            ProgressValue = p.TotalCount;
            IsProgressIndeterminate = true;
            StatusMessage = "Применение транзакции...";
            return;
        }

        IsProgressIndeterminate = false;
        ProgressMax = Math.Max(1, p.TotalCount);
        ProgressValue = p.ProcessedCount;

        if (p.Stage == NumberingStage.Writing && p.TotalCount > 0)
        {
            StatusMessage = $"Запись номеров: {p.ProcessedCount} из {p.TotalCount}";
        }
    }

    private void ApplyLoadedCategory(CategoryLoadResult loadResult)
    {
        Document.Update(loadResult.DocumentStatus);

        if (!loadResult.DocumentStatus.HasActiveDocument || !loadResult.DocumentStatus.IsSupported)
        {
            ClearData();
            return;
        }

        _scopeTracker.SetCategoryData(loadResult.AllElements, loadResult.SelectedElementIds);
        HasSelectedInModel = _scopeTracker.HasSelectedInModel;
        TotalCategoryCount = _scopeTracker.TotalCategoryCount;
    }

    private void ClearData()
    {
        _scopeTracker.Clear();
        _currentPlan = new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);
        _isPlanCurrent = false;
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
        ApplySummary.Reset();
        ViewportPreview.ResetAndClear();
        NotifyCommands();
    }

    private void ScheduleRecompute(bool immediate = false)
    {
        InvalidatePlan();
        _ = _recomputeRunner.RunAsync(RecomputePlanNowAsync, immediate ? 0 : _debounceMs);
    }

    /// <summary>Помечает план неактуальным, не убирая его с экрана: «Применить» гаснет до завершения пересчёта.</summary>
    private void InvalidatePlan()
    {
        if (!_isPlanCurrent)
        {
            return;
        }

        _isPlanCurrent = false;
        NotifyCommands();
    }

    private async Task RecomputePlanNowAsync(CancellationToken ct)
    {
        var version = Interlocked.Increment(ref _recomputeVersion);
        IsRecomputing = true;

        try
        {
            var allElements = _scopeTracker.AllElements;
            var selectedIds = _scopeTracker.SelectedInCategoryIds.ToArray();
            bool showAll = Settings.ShowAllOverride;
            string search = Settings.SearchText;
            string template = Settings.TemplateText;
            var conflictMode = Settings.SelectedConflictMode.Mode;
            double columnWidthMm = Settings.GetEffectiveColumnWidthMm();
            double rowHeightMm = Settings.GetEffectiveRowHeightMm();
            int startNumber = Settings.GetEffectiveStartNumber();
            bool previewActive = ViewportPreview.ShouldBuildScene(Document.HasValidDocument);
            var docForPreview = Document.CurrentDocument;

            var (computation, previewScene) = await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var calc = _appService.ComputePlan(
                    allElements,
                    selectedIds,
                    showAll,
                    search,
                    template,
                    conflictMode,
                    columnWidthMm,
                    rowHeightMm,
                    startNumber);

                ct.ThrowIfCancellationRequested();
                ViewportPreviewScene? scene = previewActive && docForPreview is not null
                    ? ViewportPreview.BuildScene(calc.Plan, columnWidthMm, rowHeightMm)
                    : null;

                return (calc, scene);
            }, ct);

            // Пока считали, пришёл более новый запрос — результат устарел, не публикуем.
            if (ct.IsCancellationRequested || version != Volatile.Read(ref _recomputeVersion))
            {
                return;
            }

            _currentPlan = computation.Plan;
            _isPlanCurrent = true;
            ApplyRows(computation.Plan);

            VisibleCount = computation.VisibleCount;
            ToWriteCount = computation.Plan.ToWriteCount;
            ConflictCount = computation.Plan.ConflictCount;
            SkippedCount = computation.Plan.SkippedCount;
            UnchangedCount = computation.Plan.UnchangedCount;
            IsSelectionScopeActive = computation.IsSelectionScopeActive;
            ScopeDescription = _scopeTracker.FormatScopeDescription(computation, showAll);

            ViewportPreview.PublishScene(Document.CurrentDocument, previewScene);
            NotifyCommands();
        }
        finally
        {
            if (version == Volatile.Read(ref _recomputeVersion))
            {
                IsRecomputing = false;
            }
        }
    }

    /// <summary>
    /// Показывает план: если состав и порядок элементов не изменились — обновляет строки на месте
    /// (без Reset и потери прокрутки), иначе — одна замена содержимого.
    /// </summary>
    private void ApplyRows(NumberingPlan plan)
    {
        var items = plan.Items;

        if (Rows.Count == items.Count)
        {
            bool sameOrder = true;
            for (int i = 0; i < items.Count; i++)
            {
                if (Rows[i].ElementId != items[i].Element.Id)
                {
                    sameOrder = false;
                    break;
                }
            }

            if (sameOrder)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    Rows[i].Update(items[i]);
                }

                return;
            }
        }

        var rows = new List<ElementRowViewModel>(items.Count);
        for (int i = 0; i < items.Count; i++)
        {
            rows.Add(new ElementRowViewModel(items[i]));
        }

        Rows.ReplaceAll(rows);
    }

    private void NotifyCommands()
    {
        ApplyCommand.NotifyCanExecuteChanged();
        ApplySummary.NotifyCanExecuteChanged();
    }

    private void OnSettingsCategoryChanged(object? sender, EventArgs e)
    {
        if (_isInitialized)
        {
            _ = ReloadActiveCategoryAsync();
        }
    }

    private void OnSettingsRecomputeRequested(object? sender, bool immediate) =>
        ScheduleRecompute(immediate);

    private void OnSettingsTemplateValidationChanged(object? sender, EventArgs e) =>
        NotifyCommands();

    private void OnPreviewEnabledRequested(object? sender, EventArgs e) =>
        ScheduleRecompute(immediate: true);

    private void OnSummaryRequestedForward(object? sender, ApplyResult result) =>
        SummaryRequested?.Invoke(this, result);

    private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DocumentStatusViewModel.HasValidDocument))
        {
            NotifyCommands();
        }
    }

    private void OnActiveDocumentChanged(object? sender, DocumentStatus status)
    {
        _dispatcher.Post(() =>
        {
            bool documentSwitched = Document.Update(status);

            if (!status.HasActiveDocument || !status.IsSupported)
            {
                ClearData();
                StatusMessage = status.UnsupportedReason ?? "Нет активного документа.";
                return;
            }

            if (documentSwitched)
            {
                Settings.ResetShowAllOverrideSilently();
                _ = ReloadActiveCategoryAsync();
            }
        });
    }

    private void OnDocumentClosing(object? sender, DocumentIdentity closingDoc)
    {
        _dispatcher.Post(() =>
        {
            if (Document.CurrentDocument?.Key == closingDoc.Key)
            {
                Document.MarkClosing();
                ClearData();
                StatusMessage = "Активный документ закрыт.";
            }
        });
    }

    private void OnSelectionChanged(object? sender, IReadOnlyCollection<long> selectedIds)
    {
        _dispatcher.Post(() =>
        {
            if (!Document.HasValidDocument || !_isInitialized)
            {
                return;
            }

            HasSelectedInModel = _scopeTracker.UpdateRawSelection(selectedIds);
            if (HasSelectedInModel && Settings.ShowAllOverride)
            {
                Settings.ResetShowAllOverrideSilently();
            }

            ScheduleRecompute(immediate: true);
        });
    }

    /// <summary>Модель изменилась извне (транзакция/undo/redo) — перечитываем данные с дебаунсом, игнорируя собственную запись.</summary>
    private void OnDocumentChanged(object? sender, DocumentIdentity identity)
    {
        _dispatcher.Post(() =>
        {
            if (!_isInitialized || !Document.HasValidDocument)
            {
                return;
            }

            // Собственная транзакция записи тоже поднимает DocumentChanged — после неё пересчёт идёт явно.
            if (IsBusy)
            {
                return;
            }

            // Пока событие доставлялось, документ мог смениться.
            if (Document.CurrentDocument?.Key != identity.Key)
            {
                return;
            }

            InvalidatePlan();
            _ = _loadRunner.RunAsync(LoadCategoryAndRecomputeAsync, delayMs: _modelDebounceMs);
        });
    }

    /// <summary>Очищает предпросмотр во вьюпорте, отписывается от событий и отменяет незавершенные операции.</summary>
    public void Dispose()
    {
        ViewportPreview.DisposeClear();

        _eventsSource.ActiveDocumentChanged -= OnActiveDocumentChanged;
        _eventsSource.DocumentClosing -= OnDocumentClosing;
        _eventsSource.DocumentChanged -= OnDocumentChanged;
        _eventsSource.SelectionChanged -= OnSelectionChanged;

        Settings.CategoryChanged -= OnSettingsCategoryChanged;
        Settings.RecomputeRequested -= OnSettingsRecomputeRequested;
        Settings.TemplateValidationChanged -= OnSettingsTemplateValidationChanged;
        ViewportPreview.PreviewEnabledRequested -= OnPreviewEnabledRequested;
        ApplySummary.SummaryRequested -= OnSummaryRequestedForward;
        Document.PropertyChanged -= OnDocumentPropertyChanged;

        _recomputeRunner.Dispose();
        _loadRunner.Dispose();
    }
}
