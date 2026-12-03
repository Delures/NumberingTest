using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

/// <summary>
/// Настройки плагина, сохраняемые между сеансами (JSON в пользовательском профиле).
/// </summary>
public sealed class PluginSettings
{
    /// <summary>Ключ последней выбранной категории — восстанавливается при следующем запуске.</summary>
    public string LastCategoryKey { get; set; } = "Doors";

    /// <summary>Выбранный режим разрешения конфликтов нумерации.</summary>
    public ConflictResolutionMode ConflictResolutionMode { get; set; } = ConflictResolutionMode.SkipConflictingElements;

    /// <summary>Ширина столбца сетки сортировки, мм (по умолчанию 1000).</summary>
    public double ColumnWidthMm { get; set; } = 1000.0;

    /// <summary>Высота ряда сетки сортировки, мм (по умолчанию 500).</summary>
    public double RowHeightMm { get; set; } = 500.0;

    /// <summary>Стартовое значение счетчика нумерации на каждом уровне (по умолчанию 1).</summary>
    public int StartNumber { get; set; } = 1;

    /// <summary>Настройки отдельных категорий (ключ категории → настройки); ключи сравниваются без учета регистра.</summary>
    public Dictionary<string, CategorySettings> Categories { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Создает глубокую копию настроек — чтобы правки в UI не меняли сохраненный экземпляр до Apply.
    /// </summary>
    public PluginSettings Clone()
    {
        var copy = new PluginSettings
        {
            LastCategoryKey = LastCategoryKey,
            ConflictResolutionMode = ConflictResolutionMode,
            ColumnWidthMm = ColumnWidthMm,
            RowHeightMm = RowHeightMm,
            StartNumber = StartNumber,
            Categories = new Dictionary<string, CategorySettings>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var pair in Categories)
        {
            copy.Categories[pair.Key] = new CategorySettings
            {
                Template = pair.Value.Template
            };
        }

        return copy;
    }
}