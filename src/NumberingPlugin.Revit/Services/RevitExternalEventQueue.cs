using System.Collections.Concurrent;
using Autodesk.Revit.UI;
using NumberingPlugin.Application.Abstractions;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Очередь безопасного выполнения операций в главном потоке Revit через ExternalEvent.
/// ExternalEvent.Create вызывается один раз при запуске IExternalApplication.
/// </summary>
internal sealed class RevitExternalEventQueue : IExternalEventHandler, IDisposable
{
    private readonly ConcurrentQueue<Action<UIApplication>> _queue = new();
    private readonly IAppLogger _logger;
    private ExternalEvent? _externalEvent;
    private bool _disposed;

    public RevitExternalEventQueue(IAppLogger logger)
    {
        _logger = logger;
    }

    public void Initialize()
    {
        if (_externalEvent is null)
        {
            _externalEvent = ExternalEvent.Create(this);
        }
    }

    public Task<T> RunAsync<T>(Func<UIApplication, T> work, CancellationToken ct = default)
    {
        if (_disposed || _externalEvent is null)
        {
            return Task.FromException<T>(new InvalidOperationException("Revit ExternalEvent не инициализирован или уже остановлен."));
        }

        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(ct);
        }

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

        _queue.Enqueue(uiApp =>
        {
            if (ct.IsCancellationRequested)
            {
                tcs.TrySetCanceled(ct);
                return;
            }

            try
            {
                T result = work(uiApp);
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });

        ExternalEventRequest raiseStatus = _externalEvent.Raise();
        if (raiseStatus == ExternalEventRequest.Denied)
        {
            tcs.TrySetException(new InvalidOperationException("Revit отклонил запрос ExternalEvent (возможно, выполняется выход или модальная блокировка)."));
        }

        return tcs.Task;
    }

    public void Execute(UIApplication app)
    {
        while (_queue.TryDequeue(out var work))
        {
            try
            {
                work(app);
            }
            catch (Exception ex)
            {
                _logger.Error("Необработанная ошибка в очереди ExternalEvent.", ex);
            }
        }
    }

    public string GetName() => "NumberingPluginExternalEventHandler";

    public void Dispose()
    {
        _disposed = true;
        while (_queue.TryDequeue(out _))
        {
        }

        _externalEvent?.Dispose();
        _externalEvent = null;
    }
}
