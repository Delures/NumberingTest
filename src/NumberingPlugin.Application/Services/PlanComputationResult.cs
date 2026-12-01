using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Services;

public sealed record PlanComputationResult(
    TemplateValidationResult TemplateValidation,
    NumberingPlan Plan,
    bool IsSelectionScopeActive,
    int BaseScopeCount,
    int VisibleCount,
    long ComputeElapsedMs);