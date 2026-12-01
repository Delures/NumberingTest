using NumberingPlugin.Application.Models;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Tests.Fakes;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.Tests.UI;

public sealed class MainViewModelTests
{
    private static (MainViewModel Vm, FakeRevitDocumentGateway Gateway, FakeDocumentEventsSource Events, InMemorySettingsRepository Settings) CreateSut()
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

        var settingsRepo = new InMemorySettingsRepository();
        var eventsSource = new FakeDocumentEventsSource();
        var appService = new NumberingApplicationService(
            new FakeCategoryRegistry(),
            gateway,
            settingsRepo,
            new NumberingTemplateParser(),
            new NumberingPlanner(new RowClusterSpatialSorter()),
            new FakeAppLogger());

        var vm = new MainViewModel(appService, eventsSource, debounceMs: 0);
        return (vm, gateway, eventsSource, settingsRepo);
    }

    [Fact]
    public async Task InitializeAsync_LoadsCategoryAndBuildsPreviewRows()
    {
        var (vm, _, _, _) = CreateSut();

        await vm.InitializeAsync();

        Assert.True(vm.HasValidDocument);
        Assert.Equal(3, vm.Rows.Count);
        Assert.False(vm.HasTemplateErrors);
        Assert.True(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task TemplateText_WhenInvalid_ShowsErrorImmediatelyAndDisablesApply()
    {
        var (vm, _, _, _) = CreateSut();
        await vm.InitializeAsync();

        vm.TemplateText = "Д-{НеизвестныйТокен}";

        Assert.True(vm.HasTemplateErrors);
        Assert.NotEmpty(vm.TemplateErrorText);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task SelectionChanged_ActivatesImplicitSelectionScope_AndToggleShowAllOverridesIt()
    {
        var (vm, _, eventsSource, _) = CreateSut();
        await vm.InitializeAsync();

        eventsSource.RaiseSelectionChanged(new long[] { 1 });
        await Task.Delay(40);

        Assert.True(vm.IsSelectionScopeActive);
        Assert.Single(vm.Rows);
        Assert.Equal(1L, vm.Rows[0].ElementId);

        vm.ToggleShowAllCommand.Execute(null);
        await Task.Delay(40);

        Assert.False(vm.IsSelectionScopeActive);
        Assert.True(vm.ShowAllOverride);
        Assert.Equal(3, vm.Rows.Count);
    }

    [Fact]
    public async Task DocumentClosing_ClearsTableAndBlocksApply()
    {
        var (vm, gateway, eventsSource, _) = CreateSut();
        await vm.InitializeAsync();

        eventsSource.RaiseDocumentClosing(gateway.Status.Document!);
        await Task.Delay(30);

        Assert.False(vm.HasValidDocument);
        Assert.Empty(vm.Rows);
        Assert.False(vm.ApplyCommand.CanExecute(null));
    }

    [Fact]
    public async Task ApplyCommand_WritesValuesReloadsActualStateAndRaisesSummary()
    {
        var (vm, gateway, _, _) = CreateSut();
        await vm.InitializeAsync();

        ApplyResult? summary = null;
        vm.ApplyCompleted += (_, res) => summary = res;

        await vm.ApplyCommand.ExecuteAsync(null);

        Assert.NotNull(summary);
        Assert.True(summary!.Succeeded);
        Assert.NotNull(gateway.LastApplyRequest);
        Assert.Equal(2, summary.UpdatedCount); // 3-й элемент уже имел "Д-Эт2-001"
        Assert.All(vm.Rows, r => Assert.Equal(r.NewValue, r.CurrentValue));
    }
}
