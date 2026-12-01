namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Токен литерального текста — выводится в номер без изменений.
/// </summary>
/// <param name="Text">Текст фрагмента; экранированные последовательности {{ и }} уже заменены на { и }.</param>
public sealed record LiteralToken(string Text) : TemplateToken;