using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Tests.Fakes;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.Tests.UI;

public sealed class MainViewModelTests
{
    private static (MainViewModel Vm, FakeRevitDocumentGateway Gateway, FakeDocumentEventsSource Events, InMemorySettingsRepository Settings, FakeViewportPreviewService Preview) CreateSut()
    {
        var gateway = new FakeRevitDocumentGateway();
        gateway.ElementsByCategory["Doors"] = new List<ElementSnapshot>
        {
            new(1, "Дверь ДГ-1", 10, "Эт1", 0, "", new Point3D(0, 1000, 0), false),
            new(2, "Дверь ДН-2", 10, "Эт1", 0, "", new Point3D(1000, 1000, 0), false),
            new(3, "Дверь ДГ-3", 20, "Эт2", 3000, "Д-Эт2-001", new Point3D(0, 1000, 3000), false)
        };
        gateway.ElementsByCategory["Rooms"] = new List<ElementSnapshot>
        {
            new(10, "Офис", 10, "Эт1", 0, "", new Point3D(0, 0, 0), false)
        };

        var categoryRegistry = new FakeCategoryRegistry();
        var settingsRepo = new InMemorySettingsRepository();
        var eventsSource = new FakeDocumentEventsSource();
        var previewService = new FakeViewportPreviewService();
        var logger = new FakeAppLogger();
        var templateParser = new NumberingTemplateParser();
        var sorter = new RowClusterSpatialSorter();

        var appService = new NumberingApplicationService(
            gateway,
            templateParser,
            new NumberingPlanner(sorter),
            logger);
        var settingsService = new NumberingSettingsService(categoryRegistry, settingsRepo, templateParser);
        var previewAppService = new ViewportPreviewApplicationService(
            new ViewportPreviewBuilder(sorter),
            previewService,
            logger);

        var vm = new MainViewModel(appService, settingsService, previewAppService, eventsSource, debounceMs: 0);
        return (vm, gateway, eventsSource, settingsRepo, previewService);
    }

    [Fact]
    public async Task InitializeAsync_LoadsCategoryAndBuildsPreviewRows()
    {
        var (vm, _, _, _, _) = CreateSut();

        await vm.InitializeAsync();

        Assert.True(vm.Document.HasValidDocument);
        Assert.Equal(3, vm.Rows.Count);
        Assert.False(vm.Settings.HasTemplateErrors);
        Assert.True(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task TemplateText_WhenInvalid_ShowsErrorImmediatelyAndDisablesApply()
    {
        var (vm, _, _, _, _) = CreateSut();
        await vm.InitializeAsync();

        vm.Settings.TemplateText = "Д-{НеизвестныйТокен}";

        Assert.True(vm.Settings.HasTemplateErrors);
        Assert.NotEmpty(vm.Settings.TemplateErrorText);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectionChanged_ActivatesImplicitSelectionScope_AndToggleShowAllOverridesIt()
    {
        var (vm, _, eventsSource, _, _) = CreateSut();
        await vm.InitializeAsync();

        eventsSource.RaiseSelectionChanged(new long[] { 1 });
        await Task.Delay(40);

        Assert.True(vm.IsSelectionScopeActive);
        Assert.Single(vm.Rows);
        Assert.Equal(1L, vm.Rows[0].ElementId);

        vm.Settings.ToggleShowAllCommand.Execute(null);
        await Task.Delay(40);

        Assert.False(vm.IsSelectionScopeActive);
        Assert.True(vm.Settings.ShowAllOverride);
        Assert.Equal(3, vm.Rows.Count);
    }

    [Fact]
    public async Task DocumentClosing_ClearsTableAndBlocksApply()
    {
        var (vm, gateway, eventsSource, _, _) = CreateSut();
        await vm.InitializeAsync();

        eventsSource.RaiseDocumentClosing(gateway.Status.Document!);
        await Task.Delay(30);

        Assert.False(vm.Document.HasValidDocument);
        Assert.Empty(vm.Rows);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ApplyCommand_CleanApply_DoesNotAutoOpenModalAndEnablesFooterSummaryButton()
    {
        var (vm, gateway, _, _, _) = CreateSut();
        await vm.InitializeAsync();

        ApplyResult? autoOpened = null;
        ApplyResult? manualOpened = null;
        vm.ApplyCompleted += (_, res) => autoOpened = res;
        vm.SummaryRequested += (_, res) => manualOpened = res;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Null(autoOpened);
        Assert.True(vm.ApplySummary.HasLastApplySummary);
        Assert.False(vm.ApplySummary.HasLastApplyWarningsOrSkips);
        Assert.Equal("Сводка", vm.ApplySummary.SummaryButtonText);
        Assert.NotNull(gateway.LastApplyRequest);
        Assert.All(vm.Rows, r => Assert.Equal(r.NewValue, r.CurrentValue));

        Assert.True(vm.ApplySummary.OpenSummaryCommand.CanExecute(null));
        vm.ApplySummary.OpenSummaryCommand.Execute(null);
        Assert.NotNull(manualOpened);
        Assert.Equal(2, manualOpened!.UpdatedCount);
    }

    [Fact]
    public async Task ApplyCommand_WithWarningsOnly_DoesNotAutoOpenModalButHighlightsSummaryButton()
    {
        var (vm, gateway, _, _, _) = CreateSut();
        gateway.SimulatedWarnings.Add("Дублирование значения параметра Марка");
        await vm.InitializeAsync();

        ApplyResult? autoOpened = null;
        vm.ApplyCompleted += (_, res) => autoOpened = res;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.Null(autoOpened);
        Assert.True(vm.ApplySummary.HasLastApplySummary);
        Assert.True(vm.ApplySummary.HasLastApplyWarningsOrSkips);
        Assert.Equal("Сводка (предупр.: 1)", vm.ApplySummary.SummaryButtonText);
    }

    [Fact]
    public async Task ApplyCommand_WithSkippedElements_AutoOpensSummaryModal()
    {
        var (vm, gateway, _, _, _) = CreateSut();
        gateway.SimulatedApplySkips.Add(new SkippedElementInfo(1, "Дверь ДГ-1", "Занят пользователем"));
        await vm.InitializeAsync();

        ApplyResult? autoOpened = null;
        vm.ApplyCompleted += (_, res) => autoOpened = res;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.NotNull(autoOpened);
        Assert.Single(autoOpened!.Skipped);
        Assert.True(vm.ApplySummary.HasLastApplyWarningsOrSkips);
        Assert.Equal("Сводка (пропущ.: 1)", vm.ApplySummary.SummaryButtonText);
    }

    [Fact]
    public async Task ViewportPreviewToggle_UpdatesAndClearsPreviewScene()
    {
        var (vm, _, _, _, preview) = CreateSut();
        await vm.InitializeAsync();

        vm.ViewportPreview.IsEnabled = true;
        await Task.Delay(50);

        Assert.True(vm.ViewportPreview.HasInfo);
        Assert.NotNull(preview.LastScene);
        Assert.True(preview.UpdateCalls >= 1);

        int prevUpdates = preview.UpdateCalls;
        vm.Settings.RowToleranceText = "200";
        await Task.Delay(50);
        Assert.True(preview.UpdateCalls > prevUpdates);

        vm.ViewportPreview.IsEnabled = false;
        await Task.Delay(30);

        Assert.False(vm.ViewportPreview.HasInfo);
        Assert.Null(preview.LastScene);
        Assert.True(preview.ClearCalls >= 1);
    }

    [Fact]
    public async Task WindowHiddenAndDocumentClosing_ClearViewportPreview()
    {
        var (vm, gateway, eventsSource, _, preview) = CreateSut();
        await vm.InitializeAsync();

        vm.ViewportPreview.IsEnabled = true;
        await Task.Delay(50);
        Assert.NotNull(preview.LastScene);

        int clearsBeforeHide = preview.ClearCalls;
        vm.OnWindowHidden();
        Assert.True(preview.ClearCalls > clearsBeforeHide);

        vm.OnWindowShown();
        vm.Settings.RowToleranceText = "300";
        await Task.Delay(50);
        Assert.NotNull(preview.LastScene);

        int clearsBeforeClose = preview.ClearCalls;
        eventsSource.RaiseDocumentClosing(gateway.Status.Document!);
        await Task.Delay(40);
        Assert.True(preview.ClearCalls > clearsBeforeClose);
        Assert.False(vm.ViewportPreview.HasInfo);
    }
}
