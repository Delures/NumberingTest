using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

public interface INumberingPlanner
{
    NumberingPlan BuildPlan(
        IReadOnlyList<ElementSnapshot> allCategoryElements,
        IReadOnlyList<ElementSnapshot> scopedElements,
        NumberingTemplate template,
        ConflictResolutionMode conflictMode,
        double rowToleranceMm = 500.0,
        int startNumber = 1);
}
