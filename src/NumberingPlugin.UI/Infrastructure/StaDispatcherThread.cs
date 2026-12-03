using System.Threading;
using System.Windows.Threading;

namespace NumberingPlugin.UI.Infrastructure;

/// <summary>
/// Выделенный STA-поток со своим <see cref="Dispatcher"/> и циклом сообщений WPF.
/// Позволяет окну плагина и прогресс-бару оставаться отзывчивыми, пока главный поток Revit
/// занят длинной транзакцией записи (Revit API нельзя вызывать вне его главного потока,
/// но UI может жить на другом потоке и принимать прогресс через свой Dispatcher).
/// </summary>
public sealed class StaDispatcherThread : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private Dispatcher? _dispatcher;
    private bool _disposed;

    /// <summary>Создает поток, запускает его цикл сообщений и дожидается готовности <see cref="Dispatcher"/>.</summary>
    public StaDispatcherThread(string name = "NumberingPlugin.UI")
    {
        _thread = new Thread(ThreadMain)
        {
            IsBackground = true,
            Name = name
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait();
    }

    /// <summary>true — вызов уже идёт в этом UI-потоке (можно обращаться к UI без маршалинга).</summary>
    public bool IsOnThread => Thread.CurrentThread.ManagedThreadId == _thread.ManagedThreadId;

    /// <summary>
    /// Синхронно выполняет действие в UI-потоке (или сразу, если вызов уже в нём).
    /// Блокирует вызывающий поток до завершения действия — использовать только для коротких операций.
    /// </summary>
    public void Invoke(Action action)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        Dispatcher dispatcher = _dispatcher
            ?? throw new InvalidOperationException("UI-поток ещё не запущен.");

        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.Invoke(action);
        }
    }

    /// <summary>Асинхронно ставит действие в очередь UI-потока, не блокируя вызывающий поток.</summary>
    public void Post(Action action)
    {
        if (action is null)
        {
            throw new ArgumentNullException(nameof(action));
        }

        Dispatcher? dispatcher = _dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            return;
        }

        dispatcher.BeginInvoke(action);
    }

    /// <summary>Тело STA-потока: захватывает Dispatcher, ставит WPF-SynchronizationContext и крутит цикл сообщений.</summary>
    private void ThreadMain()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(_dispatcher));
        _ready.Set();
        Dispatcher.Run();
    }

    /// <summary>Останавливает цикл сообщений и дожидается завершения потока.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Dispatcher? dispatcher = _dispatcher;
        if (dispatcher is not null)
        {
            try
            {
                dispatcher.InvokeShutdown();
            }
            catch
            {
                // Поток мог уже завершиться — остановка не критична.
            }
        }

        // Поток фоновый (IsBackground = true), поэтому при неудачном Join процесс Revit не зависнет.
        if (_thread.IsAlive)
        {
            _thread.Join(TimeSpan.FromSeconds(2));
        }

        _ready.Dispose();
    }
}
