namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Запланированный номер одного элемента: целевое значение, статус и детали конфликта.
/// </summary>
/// <param name="Element">Снимок элемента, для которого рассчитан номер.</param>
/// <param name="PlannedValue">Вычисленное по шаблону целевое значение; для ReadOnlySkipped — текущее значение элемента (запись невозможна).</param>
/// <param name="Status">Статус, определяющий судьбу элемента при записи.</param>
/// <param name="HasConflict">true, если вычисленный номер уже занят элементами той же категории вне текущего охвата (сравнение без учета регистра).</param>
/// <param name="ConflictingOutsideElementIds">Id элементов вне охвата, занявших этот номер; пусто при отсутствии конфликта.</param>
/// <param name="Note">Пояснение для пользователя: причина пропуска или описание конфликта; null в обычном случае.</param>
public sealed record PlannedElementNumber(
    ElementSnapshot Element,
    string PlannedValue,
    PlannedElementStatus Status,
    bool HasConflict,
    IReadOnlyList<long> ConflictingOutsideElementIds,
    string? Note = null)
{
    /// <summary>
    /// true, если значение элемента подлежит записи в модель (WillUpdate или ConflictAllowed).
    /// </summary>
    public bool ShouldWrite =>
        Status is PlannedElementStatus.WillUpdate
            or PlannedElementStatus.ConflictAllowed;
}