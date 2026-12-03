using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Application.Services;

/// <summary>
/// Управляет справочником категорий нумерации, персистентными пользовательскими настройками
/// и синхронной валидацией шаблонов нумерации.
/// </summary>
public sealed class NumberingSettingsService
{
    private readonly ICategoryRegistry _categoryRegistry;
    private readonly ISettingsRepository _settingsRepository;
    private readonly ITemplateParser _templateParser;

    /// <summary>Создает сервис настроек и категорий с необходимыми портовыми зависимостями.</summary>
    public NumberingSettingsService(
        ICategoryRegistry categoryRegistry,
        ISettingsRepository settingsRepository,
        ITemplateParser templateParser)
    {
        _categoryRegistry = categoryRegistry;
        _settingsRepository = settingsRepository;
        _templateParser = templateParser;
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
}
