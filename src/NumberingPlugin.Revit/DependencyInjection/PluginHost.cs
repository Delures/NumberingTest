using System.Windows;
using System.Windows.Interop;
using Autodesk.Revit.UI;
using Microsoft.Extensions.DependencyInjection;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Infrastructure;
using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Revit.Categories;
using NumberingPlugin.Revit.Services;
using NumberingPlugin.UI.Infrastructure;
using NumberingPlugin.UI.ViewModels;
using NumberingPlugin.UI.Views;

namespace NumberingPlugin.Revit.DependencyInjection;

/// <summary>
/// Корень композиции плагина: строит MS.DI-контейнер (Domain → Application → Revit-адаптеры → UI),
/// владеет жизненным циклом главного окна и является единственной точкой доступа через <see cref="Instance"/>.
/// </summary>
internal sealed class PluginHost : IDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly RevitDocumentEventsBridge _eventsBridge;
    private readonly RevitExternalEventQueue _eventQueue;
    private readonly RevitGridPreviewServer _gridPreviewServer;
    private readonly StaDispatcherThread _uiThread;
    private MainWindow? _window;

    /// <summary>Единственный экземпляр хоста; null до <see cref="Start"/> и после <see cref="Stop"/>.</summary>
    public static PluginHost? Instance { get; private set; }

    /// <summary>Забирает из контейнера мост событий, очередь ExternalEvent и DirectContext3D-сервер — они нужны хосту напрямую.</summary>
    private PluginHost(ServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _eventsBridge = serviceProvider.GetRequiredService<RevitDocumentEventsBridge>();
        _eventQueue = serviceProvider.GetRequiredService<RevitExternalEventQueue>();
        _gridPreviewServer = serviceProvider.GetRequiredService<RevitGridPreviewServer>();

        // Выделенный STA-поток для окна: Revit API остаётся на главном потоке (через ExternalEvent),
        // а окно и прогресс-бар крутят собственный Dispatcher даже во время долгой транзакции записи.
        _uiThread = new StaDispatcherThread();
    }

    /// <summary>
    /// Вызывается из <c>App.OnStartup</c>: регистрирует все сервисы синглтонами, строит провайдер,
    /// инициализирует очередь ExternalEvent, регистрирует DirectContext3D-сервер предпросмотра и подписывается на события Revit.
    /// Повторный вызов игнорируется (защита от двойной загрузки сборки).
    /// </summary>
    public static void Start(UIControlledApplication uiControlledApp)
    {
        if (Instance is not null)
        {
            return;
        }

        var services = new ServiceCollection();

        // Domain
        services.AddSingleton<ITemplateParser, NumberingTemplateParser>();
        services.AddSingleton<ISpatialSorter, SpatialGridSorter>();
        services.AddSingleton<INumberingPlanner, NumberingPlanner>();
        services.AddSingleton<IViewportPreviewBuilder, ViewportPreviewBuilder>();

        // Application & Persistence
        services.AddSingleton<IAppLogger>(_ => new FileAppLogger());
        services.AddSingleton<ISettingsRepository>(sp => new JsonSettingsRepository(sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton<NumberingSettingsService>();
        services.AddSingleton<ViewportPreviewApplicationService>();
        services.AddSingleton<NumberingApplicationService>();

        // Revit Infrastructure
        services.AddSingleton<RevitCategoryRegistry>();
        services.AddSingleton<ICategoryRegistry>(sp => sp.GetRequiredService<RevitCategoryRegistry>());
        services.AddSingleton<RevitDocumentReader>();
        services.AddSingleton<RevitDocumentWriter>();
        services.AddSingleton<RevitExternalEventQueue>();
        services.AddSingleton<IRevitDocumentGateway, RevitDocumentGateway>();
        services.AddSingleton<RevitGridPreviewServer>();
        services.AddSingleton<IViewportPreviewService, RevitViewportPreviewService>();
        services.AddSingleton<RevitDocumentEventsBridge>();
        services.AddSingleton<IDocumentEventsSource>(sp => sp.GetRequiredService<RevitDocumentEventsBridge>());

        // UI
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        ServiceProvider provider = services.BuildServiceProvider();
        var host = new PluginHost(provider);
        host._eventQueue.Initialize();
        host._gridPreviewServer.Register();
        host._eventsBridge.Attach(uiControlledApp);
        provider.GetRequiredService<IAppLogger>().Info("NumberingPlugin запущен.");

        Instance = host;
    }

    /// <summary>
    /// Показывает главное окно или активирует существующее (создается заново, если предыдущее
    /// было закрыто/уничтожено). Окно привязывается к главному окну Revit как owner — не теряется
    /// при переключении приложений; при каждой активации данные перечитываются (<c>RefreshOnActivate</c>).
    /// </summary>
    public void ShowOrActivateWindow(UIApplication uiApp)
    {
        // HWND Revit читаем в главном потоке (обращение к Revit API), а окно создаём/показываем
        // уже в выделенном UI-потоке — иначе WPF-окно нельзя было бы там держать.
        IntPtr ownerHandle = uiApp.MainWindowHandle;
        _uiThread.Invoke(() => ShowOrActivateWindowOnUiThread(ownerHandle));
    }

    /// <summary>Создаёт (при необходимости) и активирует окно — выполняется только в UI-потоке.</summary>
    private void ShowOrActivateWindowOnUiThread(IntPtr ownerHandle)
    {
        if (_window is null || !PresentationSource.FromVisual(_window)?.IsDisposed == false)
        {
            _window = _serviceProvider.GetRequiredService<MainWindow>();
        }

        new WindowInteropHelper(_window)
        {
            Owner = ownerHandle
        };

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        if (!_window.IsVisible)
        {
            _window.Show();
        }

        _window.RefreshOnActivate();
        _window.Activate();
    }

    /// <summary>Доступ к логгеру для кода вне контейнера (например, команд ленты).</summary>
    public IAppLogger GetLogger() => _serviceProvider.GetRequiredService<IAppLogger>();

    /// <summary>Останавливает плагин при выходе из Revit: освобождает <see cref="Instance"/>.</summary>
    public static void Stop()
    {
        Instance?.Dispose();
        Instance = null;
    }

    /// <summary>
    /// Закрывает окно (предварительно выставив <c>AllowClose</c> — иначе закрытие перехватывается),
    /// отписывается от событий Revit, снимает регистрацию DirectContext3D-сервера, освобождает очередь ExternalEvent и DI-контейнер.
    /// </summary>
    public void Dispose()
    {
        try
        {
            _uiThread.Invoke(() =>
            {
                if (_window is not null)
                {
                    _window.AllowClose = true;
                    _window.Close();
                    _window = null;
                }
            });
        }
        catch
        {
            // Игнорируем ошибки закрытия окна при завершении Revit.
        }

        _eventsBridge.Detach();
        _gridPreviewServer.Clear();
        _gridPreviewServer.Unregister();
        _gridPreviewServer.Dispose();
        _eventQueue.Dispose();
        _uiThread.Dispose();
        _serviceProvider.Dispose();
    }
}
