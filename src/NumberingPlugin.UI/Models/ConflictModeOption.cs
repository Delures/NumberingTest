using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.Models;

public sealed record ConflictModeOption(
    ConflictResolutionMode Mode,
    string Title,
    string Description);