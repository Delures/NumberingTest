using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

public sealed record CategoryLoadResult(
    DocumentStatus DocumentStatus,
    string CategoryKey,
    IReadOnlyList<ElementSnapshot> AllElements,
    IReadOnlyCollection<long> SelectedElementIds,
    long LoadElapsedMs);