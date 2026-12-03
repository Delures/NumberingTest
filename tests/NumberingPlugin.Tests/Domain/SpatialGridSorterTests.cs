using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class SpatialGridSorterTests
{
    private readonly SpatialGridSorter _sorter = new();

    [Fact]
    public void SortWithinLevel_OrdersRowsTopToBottomAndColumnsLeftToRight()
    {
        // Сетка 1000 × 500: два ряда по два столбца.
        var elements = new[]
        {
            CreateElem(3, 0, 9500),
            CreateElem(2, 1000, 10000),
            CreateElem(1, 0, 10000),
            CreateElem(4, 1000, 9500)
        };

        var sorted = _sorter.SortWithinLevel(elements, columnWidthMm: 1000, rowHeightMm: 500);

        Assert.Equal(new long[] { 1, 2, 3, 4 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void SortWithinLevel_SortsWithinCellByDistanceFromTopLeftThenById()
    {
        var elements = new[]
        {
            CreateElem(2, 200, 9900),
            CreateElem(1, 100, 9900)
        };

        var sorted = _sorter.SortWithinLevel(elements, columnWidthMm: 1000, rowHeightMm: 500);

        Assert.Equal(new long[] { 1, 2 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void SortWithinLevel_IdenticalPositions_BreaksTiesById()
    {
        var elements = new[]
        {
            CreateElem(99, 1000, 1000),
            CreateElem(12, 1000, 1000),
            CreateElem(45, 1000, 1000)
        };

        var sorted = _sorter.SortWithinLevel(elements, 1000, 500);

        Assert.Equal(new long[] { 12, 45, 99 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void SortWithinLevel_AppendsUnpositionedAtEndSortedById()
    {
        var elements = new ElementSnapshot[]
        {
            CreateElem(10, 2000, 1000),
            new(50, "Unplaced-50", 1, "Этаж 1", 0, "", null, false),
            CreateElem(30, 500, 1000),
            new(20, "Unplaced-20", 1, "Этаж 1", 0, "", null, false)
        };

        var sorted = _sorter.SortWithinLevel(elements, 1000, 500);

        Assert.Equal(new long[] { 30, 10, 20, 50 }, sorted.Select(e => e.Id).ToArray());
    }

    [Fact]
    public void ClusterWithinLevel_ReturnsGridRowsColumnsAndBounds()
    {
        var elements = new[]
        {
            CreateElem(1, 0, 10000),
            CreateElem(2, 1000, 10000),
            CreateElem(3, 0, 9500),
            CreateElem(4, 1000, 9500)
        };

        var grid = _sorter.ClusterWithinLevel(elements, columnWidthMm: 1000, rowHeightMm: 500);

        Assert.Equal(0, grid.MinX);
        Assert.Equal(1000, grid.MaxX);
        Assert.Equal(9500, grid.MinY);
        Assert.Equal(10000, grid.MaxY);

        Assert.Equal(2, grid.Rows.Count);
        Assert.Equal(0, grid.Rows[0].RowIndex);
        Assert.Equal(10000, grid.Rows[0].TopY);
        Assert.Equal(9500, grid.Rows[0].BottomY);
        Assert.Equal(new long[] { 1, 2 }, grid.Rows[0].Elements.Select(e => e.Id).ToArray());

        Assert.Equal(1, grid.Rows[1].RowIndex);
        Assert.Equal(9500, grid.Rows[1].TopY);
        Assert.Equal(9000, grid.Rows[1].BottomY);
        Assert.Equal(new long[] { 3, 4 }, grid.Rows[1].Elements.Select(e => e.Id).ToArray());

        Assert.Equal(new double[] { 1000 }, grid.ColumnXs);
        Assert.Empty(grid.Unpositioned);
    }

    [Fact]
    public void ClusterWithinLevel_SkipsEmptyRowsAndKeepsRealRowIndices()
    {
        // Один элемент в верхнем ряду, один на 2 ряда ниже — пустой ряд не создаётся.
        var elements = new[]
        {
            CreateElem(1, 0, 10000),
            CreateElem(2, 0, 9000)
        };

        var grid = _sorter.ClusterWithinLevel(elements, columnWidthMm: 1000, rowHeightMm: 500);

        Assert.Equal(2, grid.Rows.Count);
        Assert.Equal(0, grid.Rows[0].RowIndex);
        Assert.Equal(2, grid.Rows[1].RowIndex); // реальный индекс ряда 2 (ряд 1 пуст)
        Assert.Equal(10000, grid.Rows[0].TopY);
        Assert.Equal(9000, grid.Rows[1].TopY);
        Assert.Equal(8500, grid.Rows[1].BottomY);
    }

    private static ElementSnapshot CreateElem(long id, double x, double y) =>
        new(id, $"Elem-{id}", 1, "Этаж 1", 0, "", new Point3D(x, y, 0), false);
}
