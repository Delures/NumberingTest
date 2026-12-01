namespace NumberingPlugin.Application.Models;

public sealed record NumberingApplyRequest(
    DocumentIdentity ExpectedDocument,
    string CategoryKey,
    IReadOnlyList<ElementWriteItem> Items);