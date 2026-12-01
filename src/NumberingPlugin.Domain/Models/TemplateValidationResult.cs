namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Результат разбора и валидации строки шаблона нумерации.
/// </summary>
/// <param name="IsValid">true, если шаблон корректен и пригоден для планирования.</param>
/// <param name="Template">Разобранный шаблон; null, если найдены ошибки.</param>
/// <param name="Errors">Сообщения об ошибках для пользователя (позиция и суть); пусто при валидном шаблоне.</param>
public sealed record TemplateValidationResult(
    bool IsValid,
    NumberingTemplate? Template,
    IReadOnlyList<string> Errors);