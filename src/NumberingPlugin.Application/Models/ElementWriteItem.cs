namespace NumberingPlugin.Application.Models;

/// <summary>
/// Один элемент для записи номера.
/// </summary>
/// <param name="ElementId">Id элемента (числовое представление Revit ElementId).</param>
/// <param name="ElementName">Отображаемое имя — используется в сообщениях о пропусках.</param>
/// <param name="NewValue">Целевое значение параметра нумерации.</param>
public sealed record ElementWriteItem(
    long ElementId,
    string ElementName,
    string NewValue);