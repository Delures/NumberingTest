namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Информация об элементе, который не был записан при применении плана (для сводного окна и логов).
/// </summary>
/// <param name="ElementId">Id элемента (числовое представление Revit ElementId).</param>
/// <param name="ElementName">Отображаемое имя элемента.</param>
/// <param name="Reason">Причина пропуска: конфликт, параметр только для чтения, удаление из модели, блокировка worksharing, ошибка записи.</param>
public sealed record SkippedElementInfo(
    long ElementId,
    string ElementName,
    string Reason);