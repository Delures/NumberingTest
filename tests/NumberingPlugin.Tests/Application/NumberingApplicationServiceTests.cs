using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Tests.Fakes;

namespace NumberingPlugin.Tests.Application;

public sealed class NumberingApplicationServiceTests
{
    [Fact]
    public void ComputePlan_UsesImplicitSelectionScopeAndDetectsOutsideConflicts()
    {
        var sorter = new RowClusterSpatialSorter();
        var service = new NumberingApplicationService(
            new FakeCategoryRegistry(),
            new FakeRevitDocumentGateway(),
            new InMemorySettingsRepository(),
            new NumberingTemplateParser(),
            new NumberingPlanner(sorter),
            new ViewportPreviewBuilder(sorter),
            new FakeViewportPreviewService(),
            new FakeAppLogger());

        var allElements = new[]
        {
            new ElementSnapshot(1, "Дверь 1", 10, "L1", 0, "", new Point3D(0, 0, 0), false),
            new ElementSnapshot(2, "Дверь 2", 10, "L1", 0, "Д-L1-001", new Point3D(1000, 0, 0), false)
        };

        var result = service.ComputePlan(
            allElements,
            selectedElementIds: new long[] { 1 },
            showAllOverride: false,
            searchText: "",
            templateText: "Д-{Уровень}-{N:000}",
            conflictMode: ConflictResolutionMode.SkipConflictingElements,
            rowToleranceMm: 500,
            startNumber: 1);

        Assert.True(result.IsSelectionScopeActive);
        Assert.Equal(1, result.VisibleCount);
        Assert.Equal(1, result.Plan.ConflictCount);
        Assert.Equal(PlannedElementStatus.ConflictSkipped, result.Plan.Items[0].Status);
    }

    [Fact]
    public void ComputePlan_ShowAllOverride_IgnoresSelectionAndAppliesSearchFilter()
    {
        var sorter = new RowClusterSpatialSorter();
        var service = new NumberingApplicationService(
            new FakeCategoryRegistry(),
            new FakeRevitDocumentGateway(),
            new InMemorySettingsRepository(),
            new NumberingTemplateParser(),
            new NumberingPlanner(sorter),
            new ViewportPreviewBuilder(sorter),
            new FakeViewportPreviewService(),
            new FakeAppLogger());

        var allElements = new[]
        {
            new ElementSnapshot(1, "Дверь ДГ", 10, "L1", 0, "", new Point3D(0, 0, 0), false),
            new ElementSnapshot(2, "Дверь ДН", 10, "L1", 0, "", new Point3D(1000, 0, 0), false)
        };

        var result = service.ComputePlan(
            allElements,
            selectedElementIds: new long[] { 1 },
            showAllOverride: true,
            searchText: "ДН",
            templateText: "Д-{N:00}",
            conflictMode: ConflictResolutionMode.SkipConflictingElements,
            rowToleranceMm: 500,
            startNumber: 1);

        Assert.False(result.IsSelectionScopeActive);
        Assert.Equal(1, result.VisibleCount);
        Assert.Equal(2L, result.Plan.Items[0].Element.Id);
        Assert.Equal("Д-01", result.Plan.Items[0].PlannedValue);
    }
}
