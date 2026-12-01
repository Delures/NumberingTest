namespace NumberingPlugin.Domain.Models;

public sealed record SkippedElementInfo(
    long ElementId,
    string ElementName,
    string Reason);