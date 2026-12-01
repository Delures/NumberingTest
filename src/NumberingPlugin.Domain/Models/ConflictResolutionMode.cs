namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Стратегия разрешения конфликтов с номерами элементов той же категории вне текущего охвата.
/// </summary>
public enum ConflictResolutionMode
{
    /// <summary>
    /// Пропустить конфликтующие элементы при записи (не создавать дубликаты).
    /// </summary>
    SkipConflictingElements = 0,

    /// <summary>
    /// Автоматически пропускать уже занятые номера (сдвигать счетчик вперед).
    /// </summary>
    SkipOccupiedNumbers = 1,

    /// <summary>
    /// Записать вычисленные номера несмотря на совпадения (разрешить дубликаты).
    /// </summary>
    AllowDuplicates = 2
}
