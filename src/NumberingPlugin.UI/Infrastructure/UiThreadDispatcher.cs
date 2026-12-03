namespace NumberingPlugin.UI.Infrastructure;

/// <summary>
/// Диспетчер выполнения действий в UI-потоке на базе <see cref="SynchronizationContext"/>,
/// захваченного при создании объекта. Используется для безопасной доставки событий Revit в UI.
/// </summary>
public sealed class UiThreadDispatcher
{
    private readonly SynchronizationContext? _uiContext;
    private readonly int _uiThreadId;

    /// <summary>Захватывает текущий <see cref="SynchronizationContext"/> и идентификатор UI-потока.</summary>
    public UiThreadDispatcher()
    {
        _uiContext = SynchronizationContext.Current;
        _uiThreadId = Thread.CurrentThread.ManagedThreadId;
    }

    /// <summary>
    /// Выполняет действие немедленно, если вызов уже идет в UI-потоке или контекст синхронизации отсутствует;
    /// иначе планирует выполнение через <see cref="SynchronizationContext.Post"/>.
    /// </summary>
    public void Post(Action action)
    {
        if (_uiContext is null || Thread.CurrentThread.ManagedThreadId == _uiThreadId)
        {
            action();
        }
        else
        {
            _uiContext.Post(_ => action(), null);
        }
    }
}
