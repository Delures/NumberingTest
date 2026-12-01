namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Базовый тип токена шаблона нумерации — фрагмента, на которые парсер разбивает строку шаблона.
/// Реализации: <see cref="LiteralToken"/> (текст), <see cref="SequenceToken"/> (счетчик), <see cref="LevelToken"/> (имя уровня).
/// </summary>
public abstract record TemplateToken;