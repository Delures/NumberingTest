using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Разбирает строку шаблона нумерации на токены и валидирует ее.
/// </summary>
public interface ITemplateParser
{
    /// <summary>
    /// Разбирает и валидирует шаблон: проверяет непустоту, парность фигурных скобок,
    /// известные подстановки ({Уровень}/{Level}, {N}, {N:000} — от 1 до 9 нулей) и обязательное наличие счетчика.
    /// </summary>
    /// <param name="pattern">Строка шаблона, например «КВ-{Уровень}-{N:00}»; null/пустая строка считается ошибкой.</param>
    /// <returns>При успехе — <c>IsValid=true</c> и разобранный <c>Template</c>; иначе — список сообщений <c>Errors</c> с позициями.</returns>
    TemplateValidationResult Parse(string? pattern);
}
