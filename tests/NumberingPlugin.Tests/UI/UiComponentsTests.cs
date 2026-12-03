using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.Infrastructure;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.Tests.UI;

public sealed class UiComponentsTests
{
    [Fact]
    public void SelectionScopeTracker_TracksCategoryIntersectionAndFormatsDescriptions()
    {
        var tracker = new SelectionScopeTracker();
        var elements = new[]
        {
            new ElementSnapshot(1, "E1", 10, "L1", 0, "", new Point3D(0, 0, 0), false),
            new ElementSnapshot(2, "E2", 10, "L1", 0, "", new Point3D(100, 0, 0), false),
            new ElementSnapshot(3, "E3", 10, "L1", 0, "", new Point3D(200, 0, 0), false)
        };

        // Выделены элемент #2 из категории и #999 из другой категории.
        tracker.SetCategoryData(elements, new long[] { 2, 999 });

        Assert.Equal(3, tracker.TotalCategoryCount);
        Assert.True(tracker.HasSelectedInModel);
        Assert.Equal(new[] { 2L }, tracker.SelectedInCategoryIds);

        var validation = new TemplateValidationResult(true, null, Array.Empty<string>());
        var emptyPlan = new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);

        var selectedComp = new PlanComputationResult(validation, emptyPlan, true, 1, 1, 0);
        Assert.Equal("Охват: выбрано в модели (1 из 3)", tracker.FormatScopeDescription(selectedComp, showAllOverride: false));

        var overriddenComp = new PlanComputationResult(validation, emptyPlan, false, 3, 2, 0);
        Assert.Equal(
            "Охват: видимые в таблице (2 из 3, выделение сброшено)",
            tracker.FormatScopeDescription(overriddenComp, showAllOverride: true));

        Assert.False(tracker.UpdateRawSelection(new long[] { 999 }));
        Assert.False(tracker.HasSelectedInModel);
        Assert.Equal(
            "Охват: видимые в таблице (2 из 3)",
            tracker.FormatScopeDescription(overriddenComp, showAllOverride: false));

        tracker.Clear();
        Assert.Equal(0, tracker.TotalCategoryCount);
        Assert.Empty(tracker.SelectedInCategoryIds);
    }

    [Fact]
    public void ApplySummaryStateViewModel_TracksSummaryFlagsCanExecuteAndReset()
    {
        bool isBusy = false;
        var summaryVm = new ApplySummaryStateViewModel(() => isBusy);
        ApplyResult? requested = null;
        summaryVm.SummaryRequested += (_, r) => requested = r;

        Assert.False(summaryVm.HasLastApplySummary);
        Assert.False(summaryVm.OpenSummaryCommand.CanExecute(null));

        var skippedResult = new ApplyResult(
            Succeeded: true,
            AbortReason: null,
            UpdatedCount: 4,
            UnchangedCount: 1,
            Skipped: new[] { new SkippedElementInfo(5, "Дверь", "Занята") },
            SuppressedWarnings: new[] { "Предупреждение" },
            ElapsedMs: 25);

        string status = summaryVm.RecordResult(skippedResult, out bool shouldAutoOpen);

        Assert.True(shouldAutoOpen);
        Assert.Contains("обновлено 4", status);
        Assert.True(summaryVm.HasLastApplySummary);
        Assert.True(summaryVm.HasLastApplyWarningsOrSkips);
        Assert.Equal("Сводка (пропущ.: 1)", summaryVm.SummaryButtonText);
        Assert.True(summaryVm.OpenSummaryCommand.CanExecute(null));

        isBusy = true;
        summaryVm.NotifyCanExecuteChanged();
        Assert.False(summaryVm.OpenSummaryCommand.CanExecute(null));

        isBusy = false;
        summaryVm.NotifyCanExecuteChanged();
        summaryVm.OpenSummaryCommand.Execute(null);
        Assert.Same(skippedResult, requested);

        summaryVm.Reset();
        Assert.False(summaryVm.HasLastApplySummary);
        Assert.False(summaryVm.HasLastApplyWarningsOrSkips);
        Assert.Equal("Сводка", summaryVm.SummaryButtonText);
        Assert.False(summaryVm.OpenSummaryCommand.CanExecute(null));
    }

    [Fact]
    public async Task DebouncedAsyncRunner_CancelsPreviousRunAndInvokesLatestCompletionOnlyOnce()
    {
        using var runner = new DebouncedAsyncRunner();
        var firstStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool firstCancelled = false;
        int finishedCalls = 0;

        Task first = runner.RunAsync(
            async ct =>
            {
                firstStarted.TrySetResult(true);
                try
                {
                    await Task.Delay(5000, ct);
                }
                catch (OperationCanceledException)
                {
                    firstCancelled = true;
                    throw;
                }
            },
            delayMs: 0,
            onFinishedIfLatest: () => Interlocked.Increment(ref finishedCalls));

        await firstStarted.Task;

        int completedValue = 0;
        Task second = runner.RunAsync(
            _ =>
            {
                completedValue = 42;
                return Task.CompletedTask;
            },
            delayMs: 10,
            onFinishedIfLatest: () => Interlocked.Increment(ref finishedCalls));

        await Task.WhenAll(first, second);

        Assert.True(firstCancelled);
        Assert.Equal(42, completedValue);
        Assert.Equal(1, finishedCalls);
    }
}
