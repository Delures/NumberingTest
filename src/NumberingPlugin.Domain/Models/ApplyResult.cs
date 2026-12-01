namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Итог применения плана нумерации к документу: результат одной транзакции записи.
/// </summary>
/// <param name="Succeeded">true, если транзакция зафиксирована; false — применение прервано до или во время записи.</param>
/// <param name="AbortReason">Причина прерывания (сменился/закрыт документ, ошибка транзакции); null при успехе.</param>
/// <param name="UpdatedCount">Число элементов, значения которых фактически записаны в параметр.</param>
/// <param name="UnchangedCount">Число элементов, не записанных потому, что текущее значение уже совпало с целевым.</param>
/// <param name="Skipped">Элементы, пропущенные при записи, с причинами.</param>
/// <param name="SuppressedWarnings">Предупреждения Revit (например, о дублирующихся номерах), подавленные препроцессором сбоев за время транзакции.</param>
/// <param name="ElapsedMs">Длительность всего применения в миллисекундах (источник [PERF]-замеров).</param>
public sealed record ApplyResult(
    bool Succeeded,
    string? AbortReason,
    int UpdatedCount,
    int UnchangedCount,
    IReadOnlyList<SkippedElementInfo> Skipped,
    IReadOnlyList<string> SuppressedWarnings,
    long ElapsedMs);