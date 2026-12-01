using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class SpatialPointSelectorTests
{
    [Fact]
    public void SelectTopLeft_VerticalWall_PicksTopEndpoint()
    {
        var points = new[]
        {
            new Point3D(1000, 0, 0),
            new Point3D(1000, 12000, 0)
        };

        Point3D? selected = SpatialPointSelector.SelectTopLeft(points);

        Assert.Equal(new Point3D(1000, 12000, 0), selected);
    }

    [Theory]
    [InlineData(0, 2000.0, 5000, 2000.4)]
    [InlineData(5000, 2000.4, 0, 2000.0)]
    public void SelectTopLeft_HorizontalWallWithSubMmNoise_AlwaysPicksLeftEndpoint(
        double x1, double y1, double x2, double y2)
    {
        var points = new[]
        {
            new Point3D(x1, y1, 0),
            new Point3D(x2, y2, 0)
        };

        Point3D? selected = SpatialPointSelector.SelectTopLeft(points);

        Assert.NotNull(selected);
        Assert.Equal(0, selected!.Value.X);
    }

    [Fact]
    public void SelectTopLeft_DiagonalOrArcTessellation_PicksTopmostPoint()
    {
        var points = new[]
        {
            new Point3D(0, 0, 0),
            new Point3D(2500, 4200, 0),
            new Point3D(5000, 1000, 0)
        };

        Point3D? selected = SpatialPointSelector.SelectTopLeft(points);

        Assert.Equal(new Point3D(2500, 4200, 0), selected);
    }

    [Fact]
    public void SelectTopLeft_EmptyList_ReturnsNull()
    {
        Assert.Null(SpatialPointSelector.SelectTopLeft(Array.Empty<Point3D>()));
    }
}
