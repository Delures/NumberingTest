namespace NumberingPlugin.Domain.Models;

public enum PlannedElementStatus
{
    Unchanged = 0,
    WillUpdate = 1,
    ConflictSkipped = 2,
    ConflictAllowed = 3,
    AutoShifted = 4,
    ReadOnlySkipped = 5
}

public sealed record PlannedElementNumber(
    ElementSnapshot Element,
    string PlannedValue,
    PlannedElementStatus Status,
    bool HasConflict,
    IReadOnlyList<long> ConflictingOutsideElementIds,
    string? Note = null)
{
    public bool ShouldWrite =>
        Status is PlannedElementStatus.WillUpdate
            or PlannedElementStatus.ConflictAllowed
            or PlannedElementStatus.AutoShifted;
}

public sealed record NumberingPlan(
    IReadOnlyList<PlannedElementNumber> Items,
    int ToWriteCount,
    int UnchangedCount,
    int ConflictCount,
    int SkippedCount,
    int AutoShiftedCount);

public sealed record SkippedElementInfo(
    long ElementId,
    string ElementName,
    string Reason);

public sealed record ApplyResult(
    bool Succeeded,
    string? AbortReason,
    int UpdatedCount,
    int UnchangedCount,
    IReadOnlyList<SkippedElementInfo> Skipped,
    IReadOnlyList<string> SuppressedWarnings,
    long ElapsedMs);
