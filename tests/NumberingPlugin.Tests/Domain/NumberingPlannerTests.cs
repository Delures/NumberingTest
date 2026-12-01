using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class NumberingPlannerTests
{
    private readonly NumberingTemplateParser _parser = new();
    private readonly NumberingPlanner _planner = new(new RowClusterSpatialSorter());

    [Fact]
    public void BuildPlan_ResetsCounterPerLevel_AndOrdersLevelsByElevationWithUnleveledLast()
    {
        var template = _parser.Parse("Д-{Уровень}-{N:00}").Template!;
        var elements = new[]
        {
            new ElementSnapshot(1, "NoLevel", null, null, null, "", new Point3D(0, 0, 0), false),
            new ElementSnapshot(2, "L2-B", 20, "Эт2", 3300, "", new Point3D(2000, 1000, 3300), false),
            new ElementSnapshot(3, "L1-A", 10, "Эт1", 0, "", new Point3D(1000, 1000, 0), false),
            new ElementSnapshot(4, "L2-A", 20, "Эт2", 3300, "", new Point3D(500, 1000, 3300), false),
            new ElementSnapshot(5, "L1-B", 10, "Эт1", 0, "", new Point3D(2500, 1000, 0), false)
        };

        var plan = _planner.BuildPlan(elements, elements, template, ConflictResolutionMode.SkipConflictingElements);

        Assert.Equal(5, plan.Items.Count);
        Assert.Equal(3L, plan.Items[0].Element.Id);
        Assert.Equal("Д-Эт1-01", plan.Items[0].PlannedValue);
        Assert.Equal(5L, plan.Items[1].Element.Id);
        Assert.Equal("Д-Эт1-02", plan.Items[1].PlannedValue);

        Assert.Equal(4L, plan.Items[2].Element.Id);
        Assert.Equal("Д-Эт2-01", plan.Items[2].PlannedValue);
        Assert.Equal(2L, plan.Items[3].Element.Id);
        Assert.Equal("Д-Эт2-02", plan.Items[3].PlannedValue);

        Assert.Equal(1L, plan.Items[4].Element.Id);
        Assert.Equal("Д-БезУровня-01", plan.Items[4].PlannedValue);
    }

    [Fact]
    public void BuildPlan_DetectsOutsideConflict_AndAppliesEachConflictStrategy()
    {
        var template = _parser.Parse("Д-{Уровень}-{N:000}").Template!;
        var scoped = new[]
        {
            new ElementSnapshot(1, "Door-1", 10, "L1", 0, "", new Point3D(0, 1000, 0), false),
            new ElementSnapshot(2, "Door-2", 10, "L1", 0, "", new Point3D(1000, 1000, 0), false)
        };
        var outside = new ElementSnapshot(99, "Door-Outside", 10, "L1", 0, "Д-L1-001", new Point3D(5000, 1000, 0), false);
        var all = new[] { scoped[0], scoped[1], outside };

        // 1. SkipConflictingElements
        var skipPlan = _planner.BuildPlan(all, scoped, template, ConflictResolutionMode.SkipConflictingElements);
        Assert.Equal(1, skipPlan.ConflictCount);
        Assert.Equal(1, skipPlan.SkippedCount);
        Assert.Equal(1, skipPlan.ToWriteCount);
        Assert.Equal(PlannedElementStatus.ConflictSkipped, skipPlan.Items[0].Status);
        Assert.Equal(99L, Assert.Single(skipPlan.Items[0].ConflictingOutsideElementIds));
        Assert.Equal(PlannedElementStatus.WillUpdate, skipPlan.Items[1].Status);

        // 2. SkipOccupiedNumbers (auto-shift)
        var shiftPlan = _planner.BuildPlan(all, scoped, template, ConflictResolutionMode.SkipOccupiedNumbers);
        Assert.Equal(0, shiftPlan.ConflictCount);
        Assert.Equal(1, shiftPlan.AutoShiftedCount);
        Assert.Equal(2, shiftPlan.ToWriteCount);
        Assert.Equal("Д-L1-002", shiftPlan.Items[0].PlannedValue);
        Assert.Equal(PlannedElementStatus.AutoShifted, shiftPlan.Items[0].Status);
        Assert.Equal("Д-L1-003", shiftPlan.Items[1].PlannedValue);

        // 3. AllowDuplicates
        var allowPlan = _planner.BuildPlan(all, scoped, template, ConflictResolutionMode.AllowDuplicates);
        Assert.Equal(1, allowPlan.ConflictCount);
        Assert.Equal(2, allowPlan.ToWriteCount);
        Assert.Equal(PlannedElementStatus.ConflictAllowed, allowPlan.Items[0].Status);
    }

    [Fact]
    public void BuildPlan_ReadOnlyElement_PreservesSpatialSlotAndIsSkipped()
    {
        var template = _parser.Parse("{N:00}").Template!;
        var elements = new[]
        {
            new ElementSnapshot(1, "E1", 10, "L1", 0, "OLD", new Point3D(0, 0, 0), true, "Занят пользователем"),
            new ElementSnapshot(2, "E2", 10, "L1", 0, "", new Point3D(1000, 0, 0), false)
        };

        var plan = _planner.BuildPlan(elements, elements, template, ConflictResolutionMode.SkipConflictingElements);

        Assert.Equal(PlannedElementStatus.ReadOnlySkipped, plan.Items[0].Status);
        Assert.Equal("OLD", plan.Items[0].PlannedValue);
        Assert.Equal("02", plan.Items[1].PlannedValue);
        Assert.Equal(1, plan.SkippedCount);
        Assert.Equal(1, plan.ToWriteCount);
    }
}
