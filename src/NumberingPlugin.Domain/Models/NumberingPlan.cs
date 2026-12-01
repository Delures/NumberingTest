namespace NumberingPlugin.Domain.Models;

public sealed record NumberingPlan(
    IReadOnlyList<PlannedElementNumber> Items,
    int ToWriteCount,
    int UnchangedCount,
    int ConflictCount,
    int SkippedCount,
    int AutoShiftedCount);