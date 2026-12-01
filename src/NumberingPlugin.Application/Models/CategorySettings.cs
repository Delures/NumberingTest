namespace NumberingPlugin.Application.Models;

/// <summary>
/// Настройки одной категории нумерации.
/// </summary>
public sealed class CategorySettings
{
    /// <summary>Пользовательский шаблон нумерации; при пустом значении используется DefaultTemplate категории.</summary>
    public string Template { get; set; } = string.Empty;
}