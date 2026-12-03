using NumberingPlugin.Application.Models;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Tests.Fakes;

namespace NumberingPlugin.Tests.Application;

public sealed class NumberingApplicationServiceTests
{
    private static NumberingApplicationService CreateAppService()
    {
        var sorter = new SpatialGridSorter();
        return new NumberingApplicationService(
            new FakeRevitDocumentGateway(),
            new NumberingTemplateParser(),
            new NumberingPlanner(sorter),
            new FakeAppLogger());
    }

    [Fact]
    public void ComputePlan_UsesImplicitSelectionScopeAndDetectsOutsideConflicts()
    {
        var service = CreateAppService();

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
            templateText: "Д-{Уровень}-{N:3}",
            conflictMode: ConflictResolutionMode.SkipConflictingElements,
            columnWidthMm: 1000,
            rowHeightMm: 500,
            startNumber: 1);

        Assert.True(result.IsSelectionScopeActive);
        Assert.Equal(1, result.VisibleCount);
        Assert.Equal(1, result.Plan.ConflictCount);
        Assert.Equal(PlannedElementStatus.ConflictSkipped, result.Plan.Items[0].Status);
    }

    [Fact]
    public void ComputePlan_ShowAllOverride_IgnoresSelectionAndAppliesSearchFilter()
    {
        var service = CreateAppService();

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
            templateText: "Д-{N:2}",
            conflictMode: ConflictResolutionMode.SkipConflictingElements,
            columnWidthMm: 1000,
            rowHeightMm: 500,
            startNumber: 1);

        Assert.False(result.IsSelectionScopeActive);
        Assert.Equal(1, result.VisibleCount);
        Assert.Equal(2L, result.Plan.Items[0].Element.Id);
        Assert.Equal("Д-01", result.Plan.Items[0].PlannedValue);
    }

    [Fact]
    public void SettingsService_ResolvesCategoryTemplatesAndPersistsSettings()
    {
        var repo = new InMemorySettingsRepository();
        var settingsService = new NumberingSettingsService(
            new FakeCategoryRegistry(),
            repo,
            new NumberingTemplateParser());

        var rooms = settingsService.GetCategoryOrDefault("rooms");
        Assert.Equal("Rooms", rooms.Key);

        var fallback = settingsService.GetCategoryOrDefault("UnknownCategory");
        Assert.Equal("Walls", fallback.Key);

        var settings = settingsService.LoadSettings();
        Assert.Equal(rooms.DefaultTemplate, settingsService.GetTemplateForCategory(settings, rooms));

        settings.Categories["Rooms"] = new CategorySettings { Template = "П-{N:2}" };
        settingsService.SaveSettings(settings);

        var reloaded = settingsService.LoadSettings();
        Assert.Equal("П-{N:2}", settingsService.GetTemplateForCategory(reloaded, rooms));
        Assert.True(settingsService.ValidateTemplate("П-{N:2}").IsValid);
        Assert.False(settingsService.ValidateTemplate("П-{Bad}").IsValid);
    }

    [Fact]
    public async Task ViewportPreviewApplicationService_BuildsUpdatesAndClearsPreview()
    {
        var previewGateway = new FakeViewportPreviewService();
        var previewAppService = new ViewportPreviewApplicationService(
            new ViewportPreviewBuilder(new SpatialGridSorter()),
            previewGateway,
            new FakeAppLogger());

        var elem = new ElementSnapshot(1, "E1", 10, "Эт1", 0, "", new Point3D(0, 1000, 0), false);
        var plan = new NumberingPlan(
            new[] { new PlannedElementNumber(elem, "1", PlannedElementStatus.WillUpdate, false, Array.Empty<long>()) },
            1,
            0,
            0,
            0);

        var scene = previewAppService.BuildPreview(plan, 1000.0, 500.0);
        Assert.False(scene.IsEmpty);
        Assert.Single(scene.Layers);

        var doc = new DocumentIdentity("doc-1", "Test.rvt", @"C:\Test.rvt");
        await previewAppService.UpdatePreviewAsync(doc, scene);
        Assert.Equal(1, previewGateway.UpdateCalls);
        Assert.Same(scene, previewGateway.LastScene);

        await previewAppService.ClearPreviewAsync();
        Assert.Equal(1, previewGateway.ClearCalls);
        Assert.Null(previewGateway.LastScene);
    }
}
