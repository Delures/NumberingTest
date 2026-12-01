using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

public sealed record DocumentIdentity(
    string Key,
    string Title,
    string PathName);

public sealed record DocumentStatus(
    bool HasActiveDocument,
    bool IsSupported,
    string? UnsupportedReason,
    DocumentIdentity? Document);

public sealed record CategoryLoadResult(
    DocumentStatus DocumentStatus,
    string CategoryKey,
    IReadOnlyList<ElementSnapshot> AllElements,
    IReadOnlyCollection<long> SelectedElementIds,
    long LoadElapsedMs);

public sealed record ElementWriteItem(
    long ElementId,
    string ElementName,
    string NewValue);

public sealed record NumberingApplyRequest(
    DocumentIdentity ExpectedDocument,
    string CategoryKey,
    IReadOnlyList<ElementWriteItem> Items);

public sealed record ApplyWithReloadResult(
    ApplyResult ApplyResult,
    CategoryLoadResult? ReloadedCategory);
