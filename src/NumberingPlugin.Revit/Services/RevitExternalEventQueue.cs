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

    /// <summary>Создает экземпляр ExternalEvent; вызывается один раз при старте плагина (PluginHost.Start).</summary>
    public void Initialize()
    {
        if (_externalEvent is null)
        {
            _externalEvent = ExternalEvent.Create(this);
        }
    }

    /// <summary>
    /// Ставит работу в очередь и поднимает ExternalEvent; возвращает Task, который завершится
    /// в основном потоке Revit. TCS создан с RunContinuationsAsynchronously — продолжения вызывающей
    /// стороны не выполняются синхронно внутри Revit-потока. Отмена проверяется дважды: до постановки
    /// в очередь и в момент исполнения. Если Revit отклонил Raise (выход из приложения, модальная
    /// блокировка), Task завершается исключением.
    /// </summary>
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

    /// <summary>
    /// Callback IExternalEventHandler — вызывается Revit в основном потоке: исполняет всю накопленную
    /// очередь. Необработанная ошибка логируется и не прерывает остальные задачи.
    /// </summary>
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

    /// <summary>Имя обработчика — отображается в диагностике ExternalEvent Revit.</summary>
    public string GetName() => "NumberingPluginExternalEventHandler";

    /// <summary>Помечает очередь остановленной, сбрасывает накопленные работы и освобождает ExternalEvent.</summary>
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
