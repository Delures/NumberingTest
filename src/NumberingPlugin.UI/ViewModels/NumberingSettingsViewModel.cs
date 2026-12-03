using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Управляет пользовательскими настройками нумерации (категория, шаблон и его валидация,
/// строка поиска, допуск полосы ряда, стартовый номер, режим конфликтов и флаг сброса выделения),
/// персистентным сохранением и командами быстрой вставки токенов/очистки поиска.
/// </summary>
public sealed partial class NumberingSettingsViewModel : ObservableObject
{
    private readonly NumberingSettingsService _settingsService;
    private readonly PluginSettings _settings;

    /// <summary>Глушит partial-хуки при программной установке свойств, чтобы не запускать лишние пересчеты и сохранения.</summary>
    private bool _suppressSideEffects;

    /// <summary>Произошла смена категории пользователем — требуется перезагрузка элементов из Revit.</summary>
    public event EventHandler? CategoryChanged;

    /// <summary>Изменился параметр расчета плана; аргумент true означает немедленный пересчет без дебаунса.</summary>
    public event EventHandler<bool>? RecomputeRequested;

    /// <summary>Изменилась валидность шаблона нумерации (влияет на доступность команды «Применить»).</summary>
    public event EventHandler? TemplateValidationChanged;

    /// <summary>Список категорий нумерации из реестра (для выпадающего списка).</summary>
    public IReadOnlyList<CategoryDescriptor> Categories { get; }

    /// <summary>Варианты режима разрешения конфликтов (для выпадающего списка).</summary>
    public IReadOnlyList<ConflictModeOption> ConflictModes { get; }

    /// <summary>Текущая категория; при смене сохраняет шаблон прежней, подставляет новый и сбрасывает «игнорировать выделение».</summary>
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

    /// <summary>Ширина столбца сетки сортировки, мм (текст); некорректный ввод откатывается к значению из настроек.</summary>
    [ObservableProperty]
    private string _columnWidthText = "1000";

    /// <summary>Высота ряда сетки сортировки, мм (текст); некорректный ввод откатывается к значению из настроек.</summary>
    [ObservableProperty]
    private string _rowHeightText = "500";

    /// <summary>Стартовый номер последовательности (текст, &gt;= 1).</summary>
    [ObservableProperty]
    private string _startNumberText = "1";

    /// <summary>Выбранный режим разрешения конфликтов нумерации.</summary>
    [ObservableProperty]
    private ConflictModeOption _selectedConflictMode;

    /// <summary>«Игнорировать выделение»: при непустом выделении в модели охватом становится вся видимая таблица.</summary>
    [ObservableProperty]
    private bool _showAllOverride;

    /// <summary>Загружает списки категорий/режимов и восстанавливает сохраненные настройки без запуска побочных эффектов.</summary>
    public NumberingSettingsViewModel(NumberingSettingsService settingsService)
    {
        _settingsService = settingsService;
        Categories = _settingsService.GetCategories();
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

        _settings = _settingsService.LoadSettings();

        _suppressSideEffects = true;
        _selectedCategory = _settingsService.GetCategoryOrDefault(_settings.LastCategoryKey);
        _templateText = _settingsService.GetTemplateForCategory(_settings, _selectedCategory);
        _columnWidthText = _settings.ColumnWidthMm.ToString("0", CultureInfo.InvariantCulture);
        _rowHeightText = _settings.RowHeightMm.ToString("0", CultureInfo.InvariantCulture);
        _startNumberText = _settings.StartNumber.ToString(CultureInfo.InvariantCulture);
        _selectedConflictMode = FindConflictOption(_settings.ConflictResolutionMode);
        _suppressSideEffects = false;

        ValidateTemplateImmediate(_templateText);
    }

    /// <summary>Переносит текущие значения UI в настройки и сохраняет их на диск.</summary>
    public void Persist()
    {
        UpdateSettingsFromUi();
        _settingsService.SaveSettings(_settings);
    }

    /// <summary>Программно сбрасывает флаг «игнорировать выделение» без повторного запуска пересчета.</summary>
    public void ResetShowAllOverrideSilently()
    {
        _suppressSideEffects = true;
        ShowAllOverride = false;
        _suppressSideEffects = false;
    }

    /// <summary>Возвращает валидную ширину столбца сетки в мм (при ошибке парсинга — 1000).</summary>
    public double GetEffectiveColumnWidthMm() => ParseDimensionOrDefault(ColumnWidthText, 1000.0);

    /// <summary>Возвращает валидную высоту ряда сетки в мм (при ошибке парсинга — 500).</summary>
    public double GetEffectiveRowHeightMm() => ParseDimensionOrDefault(RowHeightText, 500.0);

    /// <summary>Возвращает валидный стартовый номер (при ошибке парсинга — 1).</summary>
    public int GetEffectiveStartNumber() => ParseStartNumberOrDefault(StartNumberText, 1);

    /// <summary>Команда очистки поля поиска.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>Дописывает токен шаблона (кнопки-подсказки над полем) в конец текста шаблона.</summary>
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
    private void ToggleShowAll() => ShowAllOverride = !ShowAllOverride;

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
        TemplateText = _settingsService.GetTemplateForCategory(_settings, newValue);
        ShowAllOverride = false;
        _suppressSideEffects = false;

        ValidateTemplateImmediate(TemplateText);
        _settingsService.SaveSettings(_settings);
        CategoryChanged?.Invoke(this, EventArgs.Empty);
    }

    partial void OnTemplateTextChanged(string value)
    {
        ValidateTemplateImmediate(value);
        if (_suppressSideEffects)
        {
            return;
        }

        _settings.Categories[SelectedCategory.Key] = new CategorySettings { Template = value };
        _settingsService.SaveSettings(_settings);
        RecomputeRequested?.Invoke(this, false);
    }

    partial void OnHasTemplateErrorsChanged(bool value) =>
        TemplateValidationChanged?.Invoke(this, EventArgs.Empty);

    partial void OnSearchTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        RecomputeRequested?.Invoke(this, false);
    }

    partial void OnColumnWidthTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        UpdateSettingsFromUi();
        _settingsService.SaveSettings(_settings);
        RecomputeRequested?.Invoke(this, false);
    }

    partial void OnRowHeightTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        UpdateSettingsFromUi();
        _settingsService.SaveSettings(_settings);
        RecomputeRequested?.Invoke(this, false);
    }

    partial void OnStartNumberTextChanged(string value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        UpdateSettingsFromUi();
        _settingsService.SaveSettings(_settings);
        RecomputeRequested?.Invoke(this, false);
    }

    partial void OnSelectedConflictModeChanged(ConflictModeOption value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        _settings.ConflictResolutionMode = value.Mode;
        _settingsService.SaveSettings(_settings);
        RecomputeRequested?.Invoke(this, true);
    }

    partial void OnShowAllOverrideChanged(bool value)
    {
        if (_suppressSideEffects)
        {
            return;
        }

        RecomputeRequested?.Invoke(this, true);
    }

    private void ValidateTemplateImmediate(string? template)
    {
        var validation = _settingsService.ValidateTemplate(template);
        HasTemplateErrors = !validation.IsValid;
        TemplateErrorText = validation.IsValid ? string.Empty : string.Join(" ", validation.Errors);
    }

    private void UpdateSettingsFromUi()
    {
        _settings.LastCategoryKey = SelectedCategory.Key;
        _settings.ConflictResolutionMode = SelectedConflictMode.Mode;
        _settings.ColumnWidthMm = ParseDimensionOrDefault(ColumnWidthText, _settings.ColumnWidthMm);
        _settings.RowHeightMm = ParseDimensionOrDefault(RowHeightText, _settings.RowHeightMm);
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

    private static double ParseDimensionOrDefault(string? raw, double fallback)
    {
        if (double.TryParse(raw?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
            && parsed >= 1)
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
}
