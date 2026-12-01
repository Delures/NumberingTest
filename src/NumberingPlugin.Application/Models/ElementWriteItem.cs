namespace NumberingPlugin.Application.Models;

public sealed record ElementWriteItem(
    long ElementId,
    string ElementName,
    string NewValue);