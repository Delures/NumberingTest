namespace NumberingPlugin.Domain.Models;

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