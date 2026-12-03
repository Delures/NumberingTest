namespace NumberingPlugin.UI.Infrastructure;

/// <summary>
/// Запускает асинхронные операции с опциональной задержкой дебаунса и семантикой
/// «последний вызов отменяет предыдущий» на базе <see cref="CancellationTokenSource"/>.
/// </summary>
public sealed class DebouncedAsyncRunner : IDisposable
{
    private CancellationTokenSource? _currentCts;
    private bool _disposed;

    /// <summary>
    /// Отменяет предыдущий незавершенный запуск, ожидает <paramref name="delayMs"/> (если больше 0)
    /// и выполняет <paramref name="work"/>. Колбэк <paramref name="onFinishedIfLatest"/> вызывается в <c>finally</c>
    /// только в том случае, если данный запуск все еще является последним.
    /// </summary>
    public async Task RunAsync(
        Func<CancellationToken, Task> work,
        int delayMs = 0,
        Action? onFinishedIfLatest = null)
    {
        if (_disposed)
        {
            return;
        }

        // Отменяем предыдущий запуск, но НЕ Dispose его CTS здесь: устаревший расчёт ещё использует
        // токен (Task.Delay / work), а преждевременный Dispose даёт ObjectDisposedException.
        _currentCts?.Cancel();
        var cts = new CancellationTokenSource();
        _currentCts = cts;

        try
        {
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, cts.Token);
            }

            if (!cts.IsCancellationRequested)
            {
                await work(cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Ожидаемая отмена более свежим запросом.
        }
        finally
        {
            if (ReferenceEquals(_currentCts, cts))
            {
                _currentCts = null;
                onFinishedIfLatest?.Invoke();
            }

            // Освобождаем собственный CTS — к этому моменту его токен уже никто не использует.
            cts.Dispose();
        }
    }

    /// <summary>Отменяет текущую активную операцию (если она запущена).</summary>
    public void Cancel()
    {
        _currentCts?.Cancel();
        _currentCts = null;
    }

    /// <summary>Отменяет незавершенную операцию и помечает раннер остановленным.</summary>
    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }
}
