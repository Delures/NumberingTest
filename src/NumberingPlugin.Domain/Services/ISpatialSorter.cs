using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

public interface ISpatialSorter
{
    IReadOnlyList<ElementSnapshot> SortWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm);
}
