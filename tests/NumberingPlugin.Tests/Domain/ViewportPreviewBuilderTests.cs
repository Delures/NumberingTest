using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class ViewportPreviewBuilderTests
{
    private readonly RowClusterSpatialSorter _sorter = new();
    private readonly ViewportPreviewBuilder _builder;

    public ViewportPreviewBuilderTests()
    {
        _builder = new ViewportPreviewBuilder(_sorter);
    }

    [Fact]
    public void Build_EmptyPlan_ReturnsEmptyScene()
    {
        var emptyPlan = new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);

        var scene = _builder.Build(emptyPlan, 500.0);

        Assert.True(scene.IsEmpty);
        Assert.Empty(scene.Layers);
        Assert.Equal(0, scene.TotalSegments);
    }

    [Fact]
    public void Build_MultiLevelPlan_BuildsRowBandsPathArrowsAndMarkersMatchingSorter()
    {
        var elements = new[]
        {
            new ElementSnapshot(1, "E1", 10, "Эт1", 0, "", new Point3D(0, 10_000, 0), false),
            new ElementSnapshot(2, "E2", 10, "Эт1", 0, "", new Point3D(2000, 9700, 0), false),
            new ElementSnapshot(3, "E3", 10, "Эт1", 0, "", new Point3D(500, 5000, 0), false),
            new ElementSnapshot(4, "E4", 10, "Эт1", 0, "", null, false),
            new ElementSnapshot(5, "E5", 20, "Эт2", 3300, "", new Point3D(1000, 2000, 3300), true, "Занят")
        };

        var items = new[]
        {
            new PlannedElementNumber(elements[0], "Эт1-001", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(elements[1], "Эт1-002", PlannedElementStatus.ConflictSkipped, true, new long[] { 99 }),
            new PlannedElementNumber(elements[2], "Эт1-003", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(elements[3], "Эт1-004", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(elements[4], "", PlannedElementStatus.ReadOnlySkipped, false, Array.Empty<long>())
        };

        var plan = new NumberingPlan(items, 2, 0, 1, 2);

        var scene = _builder.Build(plan, rowToleranceMm: 500.0);

        Assert.False(scene.IsEmpty);
        Assert.False(scene.IsSimplified);
        Assert.Equal(2, scene.Layers.Count);

        var l1 = scene.Layers[0];
        Assert.Equal(10L, l1.LevelId);
        Assert.Equal(2, l1.RowCount);
        Assert.Equal(3, l1.ElementCount); // элемент без координат (id=4) не попадает в геометрию
        Assert.Equal(2, l1.Segments.Count(s => s.Kind == PreviewLineKind.RowBandTop));
        Assert.True(l1.Segments.Count(s => s.Kind == PreviewLineKind.RowBandBottom) > 2); // пунктирные нижние границы
        Assert.Equal(4, l1.Segments.Count(s => s.Kind == PreviewLineKind.RowBandSide));
        Assert.Equal(5, l1.Segments.Count(s => s.Kind == PreviewLineKind.GridColumn)); // 2 рамки + 3 уникальных X-столбца (0, 500, 2000)
        Assert.Equal(1, l1.Segments.Count(s => s.Kind == PreviewLineKind.OrderPathInRow));
        Assert.True(l1.Segments.Count(s => s.Kind == PreviewLineKind.OrderPathRowJump) > 1); // пунктирный перенос на новый ряд
        Assert.Equal(4, l1.Segments.Count(s => s.Kind == PreviewLineKind.OrderArrow));
        Assert.Equal(10, l1.Segments.Count(s => s.Kind == PreviewLineKind.MarkerStart)); // внешний ромб (4) + ромб и перекрестие #1 (6)
        Assert.Equal(6, l1.Segments.Count(s => s.Kind == PreviewLineKind.MarkerConflict));
        Assert.Equal(6, l1.Segments.Count(s => s.Kind == PreviewLineKind.MarkerNormal));
        Assert.Equal(11, l1.Segments.Count(s => s.Kind == PreviewLineKind.OrderLabel)); // цифры 1 (2) + 2 (5) + 3 (4)

        // Проверка совпадения осевых линий полос с центрами рядов (rowMinY + rowMaxY) / 2
        // и симметричных границ ± Полоса / 2 (±250 мм для ряда с центром Y = 5000).
        var axes = l1.Segments.Where(s => s.Kind == PreviewLineKind.RowBandTop).Select(s => s.StartYMm).ToArray();
        Assert.Equal(new[] { 9850.0, 5000.0 }, axes);

        var row2BoundaryYs = l1.Segments
            .Where(s => s.Kind == PreviewLineKind.RowBandBottom && s.StartYMm < 6000.0)
            .Select(s => s.StartYMm)
            .Distinct()
            .OrderBy(y => y)
            .ToArray();
        Assert.Equal(new[] { 4750.0, 5250.0 }, row2BoundaryYs);

        var row2Sides = l1.Segments
            .Where(s => s.Kind == PreviewLineKind.RowBandSide && Math.Min(s.StartYMm, s.EndYMm) < 6000.0)
            .ToArray();
        Assert.Equal(2, row2Sides.Length);
        Assert.All(row2Sides, s =>
        {
            Assert.Equal(5250.0, s.StartYMm);
            Assert.Equal(4750.0, s.EndYMm);
        });

        var l2 = scene.Layers[1];
        Assert.Equal(20L, l2.LevelId);
        Assert.Equal(3300.0, l2.ElevationMm);
        Assert.Equal(6, l2.Segments.Count(s => s.Kind == PreviewLineKind.MarkerReadOnly)); // ромб + перекрестие
        Assert.Equal(4, l2.Segments.Count(s => s.Kind == PreviewLineKind.MarkerStart)); // внешний ромб #1 на уровне
        Assert.Equal(2, l2.Segments.Count(s => s.Kind == PreviewLineKind.OrderLabel)); // цифра 1 (2 штриха)
    }

    [Fact]
    public void Build_ZeroTolerance_DrawsOnlyTopRowLineWithoutBottomAndSides()
    {
        var items = new[]
        {
            new PlannedElementNumber(
                new ElementSnapshot(1, "E1", 10, "Эт1", 0, "", new Point3D(0, 1000, 0), false),
                "1",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>()),
            new PlannedElementNumber(
                new ElementSnapshot(2, "E2", 10, "Эт1", 0, "", new Point3D(1000, 2000, 0), false),
                "2",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>())
        };
        var plan = new NumberingPlan(items, 2, 0, 0, 0);

        var scene = _builder.Build(plan, rowToleranceMm: 0.0);

        Assert.Single(scene.Layers);
        var segs = scene.Layers[0].Segments;
        Assert.Equal(2, segs.Count(s => s.Kind == PreviewLineKind.RowBandTop));
        Assert.Equal(0, segs.Count(s => s.Kind == PreviewLineKind.RowBandBottom));
        Assert.Equal(0, segs.Count(s => s.Kind == PreviewLineKind.RowBandSide));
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
        // 5 рядов, 10 элементов (по 2 в ряду):
        // Bands = 20, Path = 9, Arrows = 18, Diamonds = 44, Crosses = 20
        var items = new List<PlannedElementNumber>();
        for (int r = 0; r < 5; r++)
        {
            double y = (5 - r) * 2000.0;
            items.Add(new PlannedElementNumber(
                new ElementSnapshot(r * 2 + 1, "E", 10, "Эт1", 0, "", new Point3D(0, y, 0), false),
                "1",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>()));
            items.Add(new PlannedElementNumber(
                new ElementSnapshot(r * 2 + 2, "E", 10, "Эт1", 0, "", new Point3D(1500, y, 0), false),
                "2",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>()));
        }

        var plan = new NumberingPlan(items, items.Count, 0, 0, 0);

        var scene = _builder.Build(plan, rowToleranceMm: 500.0, maxTotalSegments: maxBudget);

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
                    i + 1,
                    $"Elem-{i}",
                    100 + lvl,
                    $"L{lvl}",
                    lvl * 3000.0,
                    "",
                    new Point3D(rng.NextDouble() * 50_000, rng.NextDouble() * 50_000, lvl * 3000.0),
                    false),
                i.ToString(),
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>()));
        }

        var plan = new NumberingPlan(items, count, 0, 0, 0);

        var scene = _builder.Build(plan, rowToleranceMm: 500.0);

        Assert.True(scene.TotalSegments <= ViewportPreviewBuilder.DefaultMaxTotalSegments);
        Assert.True(scene.IsSimplified);
    }

    [Fact]
    public void Build_WhenVisualCenterDiffersFromSortPosition_RoutesPathAndMarkersThroughVisualCenter()
    {
        // Две стены сходятся в одном верхнем-левом углу (0, 10000), но имеют разные центры кривой.
        var horizontalWall = new ElementSnapshot(
            1,
            "Стена гор.",
            10,
            "Эт1",
            0,
            "",
            Position: new Point3D(0, 10_000, 0),
            IsParameterReadOnly: false,
            VisualCenter: new Point3D(5000, 10_000, 0));
        var verticalWall = new ElementSnapshot(
            2,
            "Стена верт.",
            10,
            "Эт1",
            0,
            "",
            Position: new Point3D(0, 10_000, 0),
            IsParameterReadOnly: false,
            VisualCenter: new Point3D(0, 5000, 0));

        var items = new[]
        {
            new PlannedElementNumber(horizontalWall, "С-1", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()),
            new PlannedElementNumber(verticalWall, "С-2", PlannedElementStatus.WillUpdate, false, Array.Empty<long>())
        };
        var plan = new NumberingPlan(items, 2, 0, 0, 0);

        var scene = _builder.Build(plan, rowToleranceMm: 500.0);

        var layer = Assert.Single(scene.Layers);
        var bandTop = Assert.Single(layer.Segments, s => s.Kind == PreviewLineKind.RowBandTop);
        Assert.Equal(10_000, bandTop.StartYMm);

        var path = Assert.Single(layer.Segments, s => s.Kind == PreviewLineKind.OrderPathInRow);
        Assert.Equal(5000, path.StartXMm);
        Assert.Equal(10_000, path.StartYMm);
        Assert.Equal(0, path.EndXMm);
        Assert.Equal(5000, path.EndYMm);
    }

    [Fact]
    public void Build_HybridExtendedRowSpanningOverTolerance_BandEnclosesAllRowElements()
    {
        var items = new[]
        {
            new PlannedElementNumber(
                new ElementSnapshot(1, "E1", 10, "Эт1", 0, "", new Point3D(0, 10_000, 0), false),
                "1",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>()),
            new PlannedElementNumber(
                new ElementSnapshot(2, "E2", 10, "Эт1", 0, "", new Point3D(2000, 9700, 0), false),
                "2",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>()),
            new PlannedElementNumber(
                new ElementSnapshot(3, "E3", 10, "Эт1", 0, "", new Point3D(4000, 9350, 0), false),
                "3",
                PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>())
        };
        var plan = new NumberingPlan(items, 3, 0, 0, 0);

        var scene = _builder.Build(plan, rowToleranceMm: 500.0);

        var layer = Assert.Single(scene.Layers);
        Assert.Equal(1, layer.RowCount);

        var bandAxis = Assert.Single(layer.Segments, s => s.Kind == PreviewLineKind.RowBandTop);
        Assert.Equal(9675.0, bandAxis.StartYMm);

        var boundaryYs = layer.Segments
            .Where(s => s.Kind == PreviewLineKind.RowBandBottom)
            .Select(s => s.StartYMm)
            .Distinct()
            .OrderBy(y => y)
            .ToArray();
        Assert.Equal(new[] { 9350.0, 10_000.0 }, boundaryYs);

        var sides = layer.Segments.Where(s => s.Kind == PreviewLineKind.RowBandSide).ToArray();
        Assert.Equal(2, sides.Length);
        Assert.All(sides, s =>
        {
            Assert.Equal(10_000.0, s.StartYMm);
            Assert.Equal(9350.0, s.EndYMm);
        });
    }
}
