using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class RowClusterSpatialSorterTests
{
    private readonly RowClusterSpatialSorter _sorter = new();

    [Fact]
    public void SortWithinLevel_OrdersTopToBottomRowByRowAndLeftToRight()
    {
        // Ряд 1 (Y ~ 10000, допуск 500): элементы 2 (X=1000, Y=10000), 1 (X=3000, Y=9750) -> сначала X=1000, затем X=3000
        // Ряд 2 (Y ~ 5000): элементы 4 (X=500, Y=5000), 3 (X=2000, Y=5100) -> сначала X=500, затем X=2000
        var elements = new[]
        {
            CreateElem(1, 3000, 9750),
            CreateElem(2, 1000, 10000),
            CreateElem(3, 2000, 5100),
            CreateElem(4, 500, 5000)
        };

        var sorted = _sorter.SortWithinLevel(elements, rowToleranceMm: 500);

        Assert.Equal(new long[] { 2, 1, 4, 3 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void SortWithinLevel_AppendsUnpositionedElementsAtEndSortedById()
    {
        var elements = new[]
        {
            new ElementSnapshot(50, "Unplaced-50", 1, "Этаж 1", 0, "", null, false),
            CreateElem(10, 2000, 1000),
            new ElementSnapshot(20, "Unplaced-20", 1, "Этаж 1", 0, "", null, false),
            CreateElem(30, 500, 1000)
        };

        var sorted = _sorter.SortWithinLevel(elements, 500);

        Assert.Equal(new long[] { 30, 10, 20, 50 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void SortWithinLevel_IdenticalCoordinates_BreaksTiesDeterministicallyById()
    {
        var elements = new[]
        {
            CreateElem(99, 1000, 1000),
            CreateElem(12, 1000, 1000),
            CreateElem(45, 1000, 1000)
        };

        var sorted = _sorter.SortWithinLevel(elements, 500);

        Assert.Equal(new long[] { 12, 45, 99 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void ClusterWithinLevel_ReturnsRowBoundsAndUnpositionedSeparately()
    {
        var elements = new[]
        {
            new ElementSnapshot(1, "E1", 1, "Этаж 1", 0, "", new Point3D(3000, 9750, 0), false),
            new ElementSnapshot(2, "E2", 1, "Этаж 1", 0, "", new Point3D(1000, 10000, 0), false),
            new ElementSnapshot(3, "E3", 1, "Этаж 1", 0, "", new Point3D(500, 5000, 0), false),
            new ElementSnapshot(4, "Unplaced", 1, "Этаж 1", 0, "", null, false)
        };

        var clustering = _sorter.ClusterWithinLevel(elements, rowToleranceMm: 500);

        Assert.Equal(2, clustering.Rows.Count);
        Assert.Equal(0, clustering.Rows[0].RowIndex);
        Assert.Equal(10000, clustering.Rows[0].AnchorYMm);
        Assert.Equal(9500, clustering.Rows[0].BandBottomYMm);
        Assert.Equal(new long[] { 2, 1 }, clustering.Rows[0].Elements.Select(e => e.Id).ToArray());

        Assert.Equal(1, clustering.Rows[1].RowIndex);
        Assert.Equal(5000, clustering.Rows[1].AnchorYMm);
        Assert.Equal(4500, clustering.Rows[1].BandBottomYMm);
        Assert.Equal(new long[] { 3 }, clustering.Rows[1].Elements.Select(e => e.Id).ToArray());

        Assert.Single(clustering.Unpositioned);
        Assert.Equal(4L, clustering.Unpositioned[0].Id);
    }

    private static ElementSnapshot CreateElem(long id, double x, double y) =>
        new(id, $"Elem-{id}", 1, "Этаж 1", 0, "", new Point3D(x, y, 0), false);
}
