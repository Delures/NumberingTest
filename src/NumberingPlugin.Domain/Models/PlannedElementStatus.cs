namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Статус запланированного элемента: определяет, будет ли значение записано в модель и почему элемент может быть пропущен.
/// </summary>
public enum PlannedElementStatus
{
    /// <summary>Текущее значение уже равно запланированному — запись не требуется.</summary>
    Unchanged = 0,

    /// <summary>Значение отличается от текущего и будет записано (конфликтов нет).</summary>
    WillUpdate = 1,

    /// <summary>Номер конфликтует с элементом вне охвата; в режиме SkipConflictingElements элемент пропускается (в сводные ConflictCount и SkippedCount).</summary>
    ConflictSkipped = 2,

    /// <summary>Номер конфликтует с элементом вне охвата; в режиме AllowDuplicates значение все равно будет записано (в сводные ToWriteCount и ConflictCount).</summary>
    ConflictAllowed = 3,

    /// <summary>Целевой параметр элемента доступен только для чтения — элемент пропускается, но слот номера за ним расходуется (счетчик инкрементируется).</summary>
    ReadOnlySkipped = 4
}