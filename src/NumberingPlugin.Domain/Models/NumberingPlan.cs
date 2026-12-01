namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Результат планирования нумерации для текущего охвата: запланированные номера всех элементов и сводные счетчики.
/// </summary>
/// <param name="Items">Запланированные номера в порядке нумерации: обход по уровням (сверху вниз по отметке, без уровня — в конце), внутри уровня — пространственная сортировка.</param>
/// <param name="ToWriteCount">Число элементов, требующих записи (сумма статусов WillUpdate и ConflictAllowed).</param>
/// <param name="UnchangedCount">Число элементов, у которых текущее значение уже совпадает с запланированным (запись не требуется).</param>
/// <param name="ConflictCount">Число элементов с конфликтом номеров вне охвата (ConflictAllowed + ConflictSkipped).</param>
/// <param name="SkippedCount">Число элементов, пропускаемых при записи (ConflictSkipped + ReadOnlySkipped).</param>
public sealed record NumberingPlan(
    IReadOnlyList<PlannedElementNumber> Items,
    int ToWriteCount,
    int UnchangedCount,
    int ConflictCount,
    int SkippedCount);