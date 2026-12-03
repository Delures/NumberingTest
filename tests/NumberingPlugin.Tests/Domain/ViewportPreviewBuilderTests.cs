using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class ViewportPreviewBuilderTests
{
    private readonly SpatialGridSorter _sorter = new();
    private readonly ViewportPreviewBuilder _builder;

    public ViewportPreviewBuilderTests()
    {
        _builder = new ViewportPreviewBuilder(_sorter);
    }

    [Fact]
    public void Build_EmptyPlan_ReturnsEmptyScene()
    {
        var emptyPlan = new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);

        var scene = _builder.Build(emptyPlan, 1000.0, 500.0);

        Assert.True(scene.IsEmpty);
        Assert.Empty(scene.Layers);
        Assert.Equal(0, scene.TotalSegments);
    }

    [Fact]
    public void Build_Grid_MakesRowBandsColumnsPathMarkersAndLabels()
    {
        // Сетка 1000 × 500: ряд 0 (y=10000) — id1, id2; ряд 1 (y=9500) — id3; id4 без координат.
        var elements = new[]
        {
            new ElementSnapshot(1, "E1", 10, "Эт1", 0, "", new Point3D(0, 10000, 0), false),
            new ElementSnapshot(2, "E2", 10, "Эт1", 0, "", new Point3D(1000, 10000, 0), false),
            new ElementSnapshot(3, "E3", 10, "Эт1", 0, "", new Point3D(0, 9500, 0), false),
            new ElementSnapshot(4, "E4", 10, "Эт1", 0, "", null, false)
        };

        var items = new[]
        {
            new PlannedElementNumber(elements[0], "1", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(elements[1], "2", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(elements[2], "3", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(elements[3], "4", PlannedElementStatus.WillUpdate, false, Array.Empty<long>())
        };
        var plan = new NumberingPlan(items, 3, 0, 0, 0);

        var scene = _builder.Build(plan, columnWidthMm: 1000.0, rowHeightMm: 500.0);

        Assert.False(scene.IsEmpty);
        Assert.False(scene.IsSimplified);

        var layer = Assert.Single(scene.Layers);
        Assert.Equal(10L, layer.LevelId);
        Assert.Equal(2, layer.RowCount);
        Assert.Equal(3, layer.ElementCount); // id4 без координат не попадает в геометрию

        // Сетка: верх/низ каждого ряда + боковые стороны + рамка со столбцом; осевых линий нет.
        Assert.Equal(0, layer.Segments.Count(s => s.Kind == PreviewLineKind.RowBandTop));
        Assert.Equal(4, layer.Segments.Count(s => s.Kind == PreviewLineKind.RowBandBottom)); // 2 ряда × (верх + низ)
        Assert.Equal(4, layer.Segments.Count(s => s.Kind == PreviewLineKind.RowBandSide));
        Assert.Equal(3, layer.Segments.Count(s => s.Kind == PreviewLineKind.GridColumn)); // 2 рамки + 1 внутренняя граница

        // Маршрут: один сегмент внутри ряда + пунктирный перенос между рядами + стрелки.
        Assert.Equal(1, layer.Segments.Count(s => s.Kind == PreviewLineKind.OrderPathInRow));
        Assert.True(layer.Segments.Count(s => s.Kind == PreviewLineKind.OrderPathRowJump) > 0);
        Assert.True(layer.Segments.Count(s => s.Kind == PreviewLineKind.OrderArrow) > 0);

        // Маркеры: старт = ромб + перекрестие (6) + внешний ромб (4); обычные = 6 на элемент.
        Assert.Equal(10, layer.Segments.Count(s => s.Kind == PreviewLineKind.MarkerStart));
        Assert.Equal(12, layer.Segments.Count(s => s.Kind == PreviewLineKind.MarkerNormal));

        // Векторные номера 1, 2, 3 = 2 + 5 + 4 штриха.
        Assert.Equal(11, layer.Segments.Count(s => s.Kind == PreviewLineKind.OrderLabel));
    }

    [Fact]
    public void Build_ReadOnlyStartElement_GetsReadOnlyMarkerAndStartOuterDiamond()
    {
        var elem = new ElementSnapshot(5, "E5", 20, "Эт2", 3300, "", new Point3D(1000, 2000, 3300), true, "Занят");
        var items = new[]
        {
            new PlannedElementNumber(elem, "", PlannedElementStatus.ReadOnlySkipped, false, Array.Empty<long>())
        };
        var plan = new NumberingPlan(items, 0, 0, 0, 1);

        var scene = _builder.Build(plan, columnWidthMm: 1000.0, rowHeightMm: 500.0);

        var layer = Assert.Single(scene.Layers);
        Assert.Equal(20L, layer.LevelId);
        Assert.Equal(1, layer.ElementCount);

        Assert.Equal(6, layer.Segments.Count(s => s.Kind == PreviewLineKind.MarkerReadOnly)); // ромб + перекрестие
        Assert.Equal(4, layer.Segments.Count(s => s.Kind == PreviewLineKind.MarkerStart));    // внешний ромб #1
        Assert.Equal(2, layer.Segments.Count(s => s.Kind == PreviewLineKind.OrderLabel));     // цифра «1»
    }

    [Theory]
    [InlineData(160)]
    [InlineData(55)]
    [InlineData(40)]
    [InlineData(28)]
    [InlineData(25)]
    [InlineData(20)]
    [InlineData(3)]
    public void Build_TightSegmentBudget_ProgressivelySimplifiesAndNeverExceedsBudget(int maxBudget)
    {
        // 5 рядов по 2 элемента: сетка 1000 × 500, ряды с шагом 2000 мм.
        var items = new List<PlannedElementNumber>();
        for (int r = 0; r < 5; r++)
        {
            double y = (5 - r) * 2000.0;
            items.Add(new PlannedElementNumber(
                new ElementSnapshot(r * 2 + 1, "E", 10, "Эт1", 0, "", new Point3D(0, y, 0), false),
                "1", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()));
            items.Add(new PlannedElementNumber(
                new ElementSnapshot(r * 2 + 2, "E", 10, "Эт1", 0, "", new Point3D(1500, y, 0), false),
                "2", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()));
        }

        var plan = new NumberingPlan(items, items.Count, 0, 0, 0);

        var scene = _builder.Build(plan, 1000.0, 500.0, maxTotalSegments: maxBudget);

        Assert.True(scene.IsSimplified);
        Assert.False(string.IsNullOrWhiteSpace(scene.SimplificationNote));
        Assert.True(scene.TotalSegments <= maxBudget);
        Assert.Equal(scene.TotalSegments, scene.Layers.Sum(l => l.Segments.Count));
    }

    [Fact]
    public void Build_15000Elements_EnforcesDefaultSegmentBudget()
    {
        const int count = 15_000;
        var items = new List<PlannedElementNumber>(count);
        var rng = new Random(123);

        for (int i = 0; i < count; i++)
        {
            int lvl = i % 10;
            items.Add(new PlannedElementNumber(
                new ElementSnapshot(
                    i + 1, $"Elem-{i}", 100 + lvl, $"L{lvl}", lvl * 3000.0, "",
                    new Point3D(rng.NextDouble() * 50_000, rng.NextDouble() * 50_000, lvl * 3000.0), false),
                i.ToString(), PlannedElementStatus.WillUpdate, false, Array.Empty<long>()));
        }

        var plan = new NumberingPlan(items, count, 0, 0, 0);

        var scene = _builder.Build(plan, 1000.0, 500.0);

        Assert.True(scene.TotalSegments <= ViewportPreviewBuilder.DefaultMaxTotalSegments);
        Assert.True(scene.IsSimplified);
    }

    [Fact]
    public void Build_WhenVisualCenterDiffersFromSortPosition_RoutesPathThroughVisualCenter()
    {
        // Две стены с одной точкой сортировки (0, 10000), но разными центрами кривой.
        var horizontalWall = new ElementSnapshot(
            1, "Стена гор.", 10, "Эт1", 0, "",
            new Point3D(0, 10_000, 0), false,
            VisualCenter: new Point3D(5000, 10_000, 0));
        var verticalWall = new ElementSnapshot(
            2, "Стена верт.", 10, "Эт1", 0, "",
            new Point3D(0, 10_000, 0), false,
            VisualCenter: new Point3D(0, 5000, 0));

        var items = new[]
        {
            new PlannedElementNumber(horizontalWall, "С-1", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(verticalWall, "С-2", PlannedElementStatus.WillUpdate, false, Array.Empty<long>())
        };
        var plan = new NumberingPlan(items, 2, 0, 0, 0);

        var scene = _builder.Build(plan, 1000.0, 500.0);

        var layer = Assert.Single(scene.Layers);
        var path = Assert.Single(layer.Segments, s => s.Kind == PreviewLineKind.OrderPathInRow);
        Assert.Equal(5000, path.StartXMm);
        Assert.Equal(10_000, path.StartYMm);
        Assert.Equal(0, path.EndXMm);
        Assert.Equal(5000, path.EndYMm);
    }
}
