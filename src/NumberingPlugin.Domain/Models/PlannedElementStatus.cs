namespace NumberingPlugin.Domain.Models;

public enum PlannedElementStatus
{
    Unchanged = 0,
    WillUpdate = 1,
    ConflictSkipped = 2,
    ConflictAllowed = 3,
    ReadOnlySkipped = 4
}