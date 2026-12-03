namespace NumberingPlugin.Application;

/// <summary>
/// Прогресс операции нумерации для UI.
/// </summary>
/// <param name="Stage">Текущий этап.</param>
/// <param name="ProcessedCount">Обработано элементов на текущем этапе.</param>
/// <param name="TotalCount">Всего элементов на текущем этапе (0 — этап без поэлементного прогресса).</param>
public sealed record NumberingProgress(
    NumberingStage Stage,
    int ProcessedCount,
    int TotalCount);
