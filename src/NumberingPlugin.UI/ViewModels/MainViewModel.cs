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

/// <summary>
/// ViewModel главного окна: координирует состояние UI, пересчет плана нумерации с дебаунсом
/// и реакции на события Revit (документ, выделение). Тяжелые вычисления уходят в Task.Run,
/// а все изменения свойств — через UI-поток (PostToUi), т.к. события Revit приходят из его потока.
/// </summary>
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
    /// <summary>Сырое выделение Revit — Id всех выделенных элементов, независимо от категории.</summary>
    private HashSet<long> _rawModelSelectionIds = new();
    /// <summary>Пересечение сырого выделения с текущей категорией — только оно влияет на охват плана.</summary>
    private List<long> _selectedInCategoryIds = new();
    private NumberingPlan _currentPlan = new(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);
    private ApplyResult? _lastApplyResult;
    private CancellationTokenSource? _recomputeCts;
    private CancellationTokenSource? _loadCts;
    /// <summary>Глушит partial-хуки при программной установке свойств (восстановление настроек, сброс флагов), чтобы не запускать лишние пересчеты и сохранения.</summary>
    private bool _suppressSideEffects;
    private bool _isInitialized;
    private bool _isWindowVisible = true;

    /// <summary>Запись в Revit завершена с пропусками — окно (MainWindow) автоматически показывает сводку.</summary>
    public event EventHandler<ApplyResult>? ApplyCompleted;

    /// <summary>Пользователь запросил сводку кнопкой — окно показывает ApplySummaryWindow.</summary>
    public event EventHandler<ApplyResult>? SummaryRequested;

    /// <summary>Сообщение об ошибке для показа пользователю (MessageBox в MainWindow).</summary>
    public event EventHandler<string>? ErrorNotification;

    /// <summary>Список категорий нумерации из реестра (для выпадающего списка).</summary>
    public IReadOnlyList<CategoryDescriptor> Categories { get; }

    /// <summary>Варианты режима разрешения конфликтов (для выпадающего списка).</summary>
    public IReadOnlyList<ConflictModeOption> ConflictModes { get; }

    /// <summary>Строки таблицы элементов; заменяются пакетно при каждом пересчете плана.</summary>
    public RangeObservableCollection<ElementRowViewModel> Rows { get; } = new();

    /// <summary>Текущая категория; при смене сохраняет шаблон прежней, подставляет новый и перезагружает элементы.</summary>
    [ObservableProperty]
    private CategoryDescriptor _selectedCategory;

    /// <summary>Текст шаблона нумерации (например «{Level}-{N}»); при каждом изменении валидируется и запускает дебаунс-пересчет.</summary>
    [ObservableProperty]
    private string _templateText = string.Empty;

    /// <summary>Ошибки валидации шаблона одной строкой; пусто, если шаблон корректен.</summary>
    [ObservableProperty]
    private string _templateErrorText = string.Empty;

    /// <summary>true — шаблон невалиден; блокирует команду «Применить».</summary>
    [ObservableProperty]
    private bool _hasTemplateErrors;

    /// <summary>Текст поиска по именам элементов; влияет на видимое множество и охват плана.</summary>
    [ObservableProperty]
    private string _searchText = string.Empty;

    /// <summary>Допуск полосы ряда, мм (текст); некорректный ввод откатывается к значению из настроек.</summary>
    [ObservableProperty]
    private string _rowToleranceText = "500";

    /// <summary>Стартовый номер последовательности (текст, &gt;= 1).</summary>
    [ObservableProperty]
    private string _startNumberText = "1";

    /// <summary>Выбранный режим разрешения конфликтов нумерации.</summary>
    [ObservableProperty]
    private ConflictModeOption _selectedConflictMode;

    /// <summary>«Игнорировать выделение»: при непустом выделении в модели охватом становится вся видимая таблица.</summary>
    [ObservableProperty]
    private bool _showAllOverride;

    /// <summary>true — в выделении Revit есть элементы текущей категории (управляет видимостью кнопки сброса охвата).</summary>
    [ObservableProperty]
    private bool _hasSelectedInModel;

    /// <summary>true — план посчитан для охвата «выделенные в модели».</summary>
    [ObservableProperty]
    private bool _isSelectionScopeActive;

    /// <summary>Текстовое описание текущего охвата для шапки таблицы.</summary>
    [ObservableProperty]
    private string _scopeDescription = "Охват: все элементы в таблице";

    /// <summary>Заголовок активного документа или «Нет активного документа».</summary>
    [ObservableProperty]
    private string _documentTitle = "Нет активного документа";

    /// <summary>Причина неподдержки документа (.rfa, режим только для чтения).</summary>
    [ObservableProperty]
    private string _documentWarning = string.Empty;

    /// <summary>true — показывать предупреждение о документе.</summary>
    [ObservableProperty]
    private bool _hasDocumentWarning;

    /// <summary>true — документ открыт и поддерживается; условие доступности команды «Применить».</summary>
    [ObservableProperty]
    private bool _hasValidDocument;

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

    /// <summary>true — есть результат последнего применения (включает кнопку «Сводка»).</summary>
    [ObservableProperty]
    private bool _hasLastApplySummary;

    /// <summary>true — в последнем применении были пропуски или подавленные предупреждения.</summary>
    [ObservableProperty]
    private bool _hasLastApplyWarningsOrSkips;

    /// <summary>Надпись кнопки «Сводка»; при пропусках/предупреждениях дополняется их количеством.</summary>
    [ObservableProperty]
    private string _summaryButtonText = "Сводка";

    /// <summary>true — включен предпросмотр полос рядов и порядка нумерации во вьюпорте Revit (кнопка «Сетка на виде»).</summary>
    [ObservableProperty]
    private bool _isViewportPreviewEnabled;

    /// <summary>Текстовая подсказка в подвале о состоянии сетки (число уровней/сегментов или причина упрощения).</summary>
    [ObservableProperty]
    private string _viewportPreviewHint = string.Empty;

    /// <summary>true — в подвале нужно отображать строку состояния предпросмотра сетки.</summary>
    [ObservableProperty]
    private bool _hasViewportPreviewInfo;

    /// <summary>true — сцена предпросмотра была автоматически упрощена из-за превышения бюджета сегментов.</summary>
    [ObservableProperty]
    private bool _isViewportPreviewSimplified;

    /// <summary>
    /// Создает ViewModel: захватывает SynchronizationContext UI-потока (события Revit приходят
    /// из своего потока и пересылаются через PostToUi), загружает списки категорий и режимов
    /// конфликтов, восстанавливает настройки (категория, шаблоны, допуск, стартовый номер, режим)
    /// под _suppressSideEffects, валидирует шаблон и подписывается на события документов.
    /// </summary>
    /// <param name="appService">Оркестратор приложения (загрузка, план, запись, настройки).</param>
    /// <param name="eventsSource">Источник событий Revit (документы, выделение).</param>
    /// <param name="debounceMs">Задержка дебаунса пересчета плана после ввода, мс.</param>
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
                ConflictResolutionMode.AllowDuplicates,
                "Разрешить дублирование",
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

    /// <summary>Первая загрузка активной категории; вызывается один раз из MainWindow.Loaded.</summary>
    public async Task InitializeAsync()
    {
        _isInitialized = true;
        await ReloadActiveCategoryAsync();
    }

    /// <summary>Переносит текущие значения UI в настройки и сохраняет их; вызывается при закрытии окна.</summary>
    public void PersistSettings()
    {
        UpdateSettingsFromUi();
        _appService.SaveSettings(_settings);
    }

    /// <summary>
    /// Смена категории: запоминает шаблон прежней категории в настройках, обновляет LastCategoryKey,
    /// подставляет шаблон новой и сбрасывает «игнорировать выделение»; сохраняет настройки
    /// и перезагружает элементы (если ViewModel уже инициализирована).
    /// </summary>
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

    /// <summary>Валидирует шаблон всегда (даже при подавлении), затем сохраняет его и ставит пересчет в дебаунс.</summary>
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

    /// <summary>Поиск изменился — дебаунс-пересчет видимого множества и плана.</summary>
    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        ScheduleRecompute();
    }

    /// <summary>Допуск рядов изменился — копирует значение в настройки (некорректный ввод откатывается), сохраняет и ставит дебаунс-пересчет.</summary>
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

    /// <summary>Стартовый номер изменился — как допуск рядов: настройки + сохранение + дебаунс-пересчет.</summary>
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

    /// <summary>Режим конфликтов изменился — сохраняет и пересчитывает план сразу (без дебаунса).</summary>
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

    /// <summary>Флаг «игнорировать выделение» изменился — немедленный пересчет плана.</summary>
    partial void OnShowAllOverrideChanged(bool value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        ScheduleRecompute(immediate: true);
    }

    /// <summary>Изменение любого из этих флагов влияет на CanExecute команд — обновляем их.</summary>
    partial void OnIsBusyChanged(bool value) => NotifyCommands();
    partial void OnHasValidDocumentChanged(bool value) => NotifyCommands();
    partial void OnHasTemplateErrorsChanged(bool value) => NotifyCommands();

    /// <summary>При переключении «Сетка на виде» немедленно пересчитывает сцену или очищает графику во вьюпорте.</summary>
    partial void OnIsViewportPreviewEnabledChanged(bool value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        if (value)
        {
            ScheduleRecompute(immediate: true);
        }
        else
        {
            ResetViewportPreviewInfo();
            _ = ClearViewportPreviewSafeAsync();
        }
    }

    /// <summary>Уведомляет ViewModel о скрытии немодального окна и очищает временный предпросмотр во вьюпорте.</summary>
    public void OnWindowHidden()
    {
        _isWindowVisible = false;
        _ = ClearViewportPreviewSafeAsync();
    }

    /// <summary>Восстанавливает признак видимости окна при повторной активации (после <see cref="OnWindowHidden"/>).</summary>
    public void OnWindowShown()
    {
        _isWindowVisible = true;
    }

    /// <summary>Команда «Обновить»: перечитывает активную категорию из Revit.</summary>
    [RelayCommand]
    private async Task RefreshAsync()
    {
        await ReloadActiveCategoryAsync();
    }

    /// <summary>Команда очистки поля поиска.</summary>
    [RelayCommand]
    private void ClearSearch()
    {
        SearchText = string.Empty;
    }

    /// <summary>Допищает токен шаблона (кнопки-подсказки над полем) в конец текста шаблона.</summary>
    /// <param name="token">Текст токена, например «{N}».</param>
    [RelayCommand]
    private void InsertToken(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            return;
        }

        TemplateText = (TemplateText ?? string.Empty) + token;
    }

    /// <summary>Переключает режим «игнорировать выделение в модели».</summary>
    [RelayCommand]
    private void ToggleShowAll()
    {
        ShowAllOverride = !ShowAllOverride;
    }

    /// <summary>«Сводка» доступна, когда не заняты и есть результат последнего применения.</summary>
    private bool CanOpenSummary() => !IsBusy && _lastApplyResult is not null;

    /// <summary>Команда «Сводка»: поднимает SummaryRequested с последним результатом применения.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenSummary))]
    private void OpenSummary()
    {
        if (_lastApplyResult is not null)
        {
            SummaryRequested?.Invoke(this, _lastApplyResult);
        }
    }

    /// <summary>«Применить» доступно: не заняты, документ валиден, шаблон без ошибок, есть что записывать.</summary>
    private bool CanApply() =>
        !IsBusy
        && HasValidDocument
        && !HasTemplateErrors
        && _currentDocument is not null
        && _currentPlan.ToWriteCount > 0;

    /// <summary>
    /// Команда «Применить»: записывает текущий план в Revit через сервис приложения.
    /// При неудаче показывает причину и перезагружает категорию (состояние могло разойтись).
    /// При успехе подменяет данные перечитанными из модели, пересчитывает план, обновляет
    /// надпись «Сводка» и статус; при наличии пропусков поднимает ApplyCompleted (окно сводки
    /// открывается автоматически). Ожидаемый документ передается в запрос — если пользователь
    /// успел переключиться, запись отклоняется стражем в Writer.
    /// </summary>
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

    /// <summary>
    /// Загружает элементы активной категории из Revit и пересчитывает план.
    /// Предыдущая незавершенная загрузка отменяется; IsBusy сбрасывается только «своим» CTS
    /// (проверка ReferenceEquals) — иначе параллельная загрузка погасила бы индикатор новой.
    /// OperationCanceledException — штатная отмена более свежим запросом, не ошибка.
    /// </summary>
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

    /// <summary>
    /// Применяет результат загрузки: обновляет статус документа; при неактивном/неподдерживаемом
    /// документе очищает все данные; иначе кеширует снапшоты, множество Id категории
    /// и сырое выделение Revit, обновляет пересечение выделения с категорией.
    /// </summary>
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

    /// <summary>Пересекает сырое выделение Revit с Id текущей категории: на охват плана влияют только «свои» элементы.</summary>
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

    /// <summary>Обновляет отображаемые свойства документа: заголовок, валидность, текст предупреждения.</summary>
    private void UpdateDocumentStatus(DocumentStatus status)
    {
        _currentDocument = status.Document;
        DocumentTitle = status.Document?.Title ?? "Нет активного документа";
        HasValidDocument = status.HasActiveDocument && status.IsSupported;
        DocumentWarning = status.UnsupportedReason ?? string.Empty;
        HasDocumentWarning = !string.IsNullOrWhiteSpace(DocumentWarning);
    }

    /// <summary>
    /// Полный сброс кешированного состояния модели: снапшоты, план, строки, счетчики, сводка
    /// и предпросмотр сетки во вьюпорте (документ закрыт или не поддерживается).
    /// </summary>
    private void ClearData()
    {
        _allElements = Array.Empty<ElementSnapshot>();
        _allElementIds = new HashSet<long>();
        _selectedInCategoryIds = new List<long>();
        _currentPlan = new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);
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
        ResetViewportPreviewInfo();
        _ = ClearViewportPreviewSafeAsync();
        NotifyCommands();
    }

    /// <summary>
    /// Планирует пересчет плана с дебаунсом: отменяет предыдущий отложенный пересчет и запускает новый.
    /// immediate=true — без задержки (смена выделения, режима конфликтов, охвата).
    /// </summary>
    private void ScheduleRecompute(bool immediate = false)
    {
        _recomputeCts?.Cancel();
        _recomputeCts?.Dispose();
        var cts = new CancellationTokenSource();
        _recomputeCts = cts;

        _ = DebounceAndRecomputeAsync(immediate ? 0 : _debounceMs, cts.Token);
    }

    /// <summary>Выжидает задержку дебаунса (отменяется более новым вводом) и запускает пересчет.</summary>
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

    /// <summary>
    /// Пересчитывает план и (при включенной сетке и видимом окне) сцену предпросмотра вне UI-потока (Task.Run):
    /// снимает слепок всех входных параметров, вызывает ComputePlan/BuildViewportPreview и строит строки таблицы.
    /// Результат публикуется только если токен не отменен: строки заменяются пакетно, обновляются счетчики,
    /// описание охвата и графика предпросмотра во вьюпорте.
    /// </summary>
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
        bool previewActive = IsViewportPreviewEnabled && _isWindowVisible && HasValidDocument;
        var docForPreview = _currentDocument;

        var (computation, rowVms, previewScene) = await Task.Run(() =>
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

            ct.ThrowIfCancellationRequested();
            ViewportPreviewScene? scene = previewActive && docForPreview is not null
                ? _appService.BuildViewportPreview(calc.Plan, tolerance)
                : null;

            return (calc, rows, scene);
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

        if (IsViewportPreviewEnabled && _isWindowVisible && _currentDocument is not null && previewScene is not null)
        {
            IsViewportPreviewSimplified = previewScene.IsSimplified;
            ViewportPreviewHint = previewScene.IsEmpty
                ? "Сетка: нет элементов с координатами"
                : previewScene.IsSimplified
                    ? (previewScene.SimplificationNote ?? $"Сетка: упрощено ({previewScene.TotalSegments} сегм.)")
                    : $"Сетка: {previewScene.Layers.Count} ур., {previewScene.TotalSegments} сегм.";
            HasViewportPreviewInfo = true;
            _ = UpdateViewportPreviewSafeAsync(_currentDocument, previewScene);
        }
        else
        {
            ResetViewportPreviewInfo();
            _ = ClearViewportPreviewSafeAsync();
        }

        NotifyCommands();
    }

    /// <summary>Синхронно валидирует шаблон: ошибки — в TemplateErrorText одной строкой и в HasTemplateErrors.</summary>
    private void ValidateTemplateImmediate(string? template)
    {
        var validation = _appService.ValidateTemplate(template);
        HasTemplateErrors = !validation.IsValid;
        TemplateErrorText = validation.IsValid ? string.Empty : string.Join(" ", validation.Errors);
    }

    /// <summary>Копирует текущие значения UI (категория, режим конфликтов, допуск, стартовый номер, шаблон) в объект настроек.</summary>
    private void UpdateSettingsFromUi()
    {
        _settings.LastCategoryKey = SelectedCategory.Key;
        _settings.ConflictResolutionMode = SelectedConflictMode.Mode;
        _settings.RowToleranceMm = ParseToleranceOrDefault(RowToleranceText, _settings.RowToleranceMm);
        _settings.StartNumber = ParseStartNumberOrDefault(StartNumberText, _settings.StartNumber);
        _settings.Categories[SelectedCategory.Key] = new CategorySettings { Template = TemplateText };
    }

    /// <summary>Ищет опцию списка по доменному режиму; неизвестное значение — первая опция («Пропускать конфликтующие»).</summary>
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

    /// <summary>Парсит допуск рядов: запятая заменяется точкой, InvariantCulture; невалидное или отрицательное значение — fallback.</summary>
    private static double ParseToleranceOrDefault(string? raw, double fallback)
    {
        if (double.TryParse(raw?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            && parsed >= 0)
        {
            return parsed;
        }

        return fallback;
    }

    /// <summary>Парсит стартовый номер: невалидное значение или &lt; 1 — fallback.</summary>
    private static int ParseStartNumberOrDefault(string? raw, int fallback)
    {
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            && parsed >= 1)
        {
            return parsed;
        }

        return fallback;
    }

    /// <summary>Обновляет доступность команд «Применить» и «Сводка» (CanExecute зависит от нескольких свойств сразу).</summary>
    private void NotifyCommands()
    {
        ApplyCommand.NotifyCanExecuteChanged();
        OpenSummaryCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Событие Revit (из потока Revit): неподдерживаемый/закрытый документ — очистка данных;
    /// переключение на другой документ — сброс «игнорировать выделение» и полная перезагрузка категории.
    /// Смена вида в том же документе данных не трогает.
    /// </summary>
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

    /// <summary>Закрывается активный документ — сбрасываем данные и показываем «Активный документ закрыт.» (чужой документ игнорируется).</summary>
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

    /// <summary>
    /// Выделение Revit изменилось (событие доступно в Revit 2023+): обновляет пересечение с категорией;
    /// если появились «свои» выделенные — сбрасывает «игнорировать выделение» (пользователь явно
    /// выбрал элементы), затем немедленный пересчет плана. До инициализации и без валидного документа — игнорируется.
    /// </summary>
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

    /// <summary>Исполняет действие в UI-потоке: напрямую, если уже в нем, иначе через SynchronizationContext, захваченный в конструкторе.</summary>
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

    /// <summary>Сбрасывает поля статуса предпросмотра сетки в подвале окна.</summary>
    private void ResetViewportPreviewInfo()
    {
        ViewportPreviewHint = string.Empty;
        HasViewportPreviewInfo = false;
        IsViewportPreviewSimplified = false;
    }

    /// <summary>Безопасно передает сцену предпросмотра в CAD-адаптер без проброса исключений в UI-поток.</summary>
    private async Task UpdateViewportPreviewSafeAsync(DocumentIdentity document, ViewportPreviewScene scene)
    {
        try
        {
            await _appService.UpdateViewportPreviewAsync(document, scene);
        }
        catch
        {
            // Ошибки обновления вьюпорта не должны ломать UI-поток.
        }
    }

    /// <summary>Безопасно очищает предпросмотр во вьюпорте без проброса исключений в UI-поток.</summary>
    private async Task ClearViewportPreviewSafeAsync()
    {
        try
        {
            await _appService.ClearViewportPreviewAsync();
        }
        catch
        {
            // Ошибки очистки вьюпорта не должны ломать UI-поток.
        }
    }

    /// <summary>Очищает предпросмотр во вьюпорте, отписывается от событий документов и отменяет незавершенные загрузки/пересчеты.</summary>
    public void Dispose()
    {
        _isWindowVisible = false;
        _ = ClearViewportPreviewSafeAsync();

        _eventsSource.ActiveDocumentChanged -= OnActiveDocumentChanged;
        _eventsSource.DocumentClosing -= OnDocumentClosing;
        _eventsSource.SelectionChanged -= OnSelectionChanged;

        _recomputeCts?.Cancel();
        _recomputeCts?.Dispose();
        _loadCts?.Cancel();
        _loadCts?.Dispose();
    }
}
