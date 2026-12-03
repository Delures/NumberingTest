using System.Threading;
using NumberingPlugin.UI.Infrastructure;

namespace NumberingPlugin.Tests.UI;

public sealed class StaDispatcherThreadTests
{
    [Fact]
    public void Invoke_RunsOnDedicatedStaThread()
    {
        int callerThreadId = Thread.CurrentThread.ManagedThreadId;

        using var ui = new StaDispatcherThread();

        int uiThreadId = 0;
        ApartmentState apartment = ApartmentState.Unknown;
        ui.Invoke(() =>
        {
            uiThreadId = Thread.CurrentThread.ManagedThreadId;
            apartment = Thread.CurrentThread.GetApartmentState();
        });

        Assert.NotEqual(callerThreadId, uiThreadId);
        Assert.Equal(ApartmentState.STA, apartment);
    }

    [Fact]
    public void Post_RunsActionOnUiThreadWithoutBlockingCaller()
    {
        int callerThreadId = Thread.CurrentThread.ManagedThreadId;

        using var ui = new StaDispatcherThread();
        using var done = new ManualResetEventSlim(false);
        int uiThreadId = 0;

        ui.Post(() =>
        {
            uiThreadId = Thread.CurrentThread.ManagedThreadId;
            done.Set();
        });

        Assert.True(done.Wait(TimeSpan.FromSeconds(5)), "Действие Post не выполнилось в UI-потоке.");
        Assert.NotEqual(callerThreadId, uiThreadId);
    }
}
