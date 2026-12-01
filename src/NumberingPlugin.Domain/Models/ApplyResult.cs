namespace NumberingPlugin.Domain.Models;

public sealed record ApplyResult(
    bool Succeeded,
    string? AbortReason,
    int UpdatedCount,
    int UnchangedCount,
    IReadOnlyList<SkippedElementInfo> Skipped,
    IReadOnlyList<string> SuppressedWarnings,
    long ElapsedMs);