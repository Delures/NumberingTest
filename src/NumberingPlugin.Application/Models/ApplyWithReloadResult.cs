using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

public sealed record ApplyWithReloadResult(
    ApplyResult ApplyResult,
    CategoryLoadResult? ReloadedCategory);