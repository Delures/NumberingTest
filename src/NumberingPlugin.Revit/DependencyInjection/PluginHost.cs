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
using NumberingPlugin.UI.ViewModels;
using NumberingPlugin.UI.Views;

namespace NumberingPlugin.Revit.DependencyInjection;

internal sealed class PluginHost : IDisposable
{
    private readonly ServiceProvider _serviceProvider;
    private readonly RevitDocumentEventsBridge _eventsBridge;
    private readonly RevitExternalEventQueue _eventQueue;
    private MainWindow? _window;

    public static PluginHost? Instance { get; private set; }

    private PluginHost(ServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _eventsBridge = serviceProvider.GetRequiredService<RevitDocumentEventsBridge>();
        _eventQueue = serviceProvider.GetRequiredService<RevitExternalEventQueue>();
    }

    public static void Start(UIControlledApplication uiControlledApp)
    {
        if (Instance is not null)
        {
            return;
        }

        var services = new ServiceCollection();

        // Domain
        services.AddSingleton<ITemplateParser, NumberingTemplateParser>();
        services.AddSingleton<ISpatialSorter, RowClusterSpatialSorter>();
        services.AddSingleton<INumberingPlanner, NumberingPlanner>();

        // Application & Persistence
        services.AddSingleton<IAppLogger>(_ => new FileAppLogger());
        services.AddSingleton<ISettingsRepository>(sp => new JsonSettingsRepository(sp.GetRequiredService<IAppLogger>()));
        services.AddSingleton<NumberingApplicationService>();

        // Revit Infrastructure
        services.AddSingleton<RevitCategoryRegistry>();
        services.AddSingleton<ICategoryRegistry>(sp => sp.GetRequiredService<RevitCategoryRegistry>());
        services.AddSingleton<RevitDocumentReader>();
        services.AddSingleton<RevitDocumentWriter>();
        services.AddSingleton<RevitExternalEventQueue>();
        services.AddSingleton<IRevitDocumentGateway, RevitDocumentGateway>();
        services.AddSingleton<RevitDocumentEventsBridge>();
        services.AddSingleton<IDocumentEventsSource>(sp => sp.GetRequiredService<RevitDocumentEventsBridge>());

        // UI
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        ServiceProvider provider = services.BuildServiceProvider();
        var host = new PluginHost(provider);
        host._eventQueue.Initialize();
        host._eventsBridge.Attach(uiControlledApp);
        provider.GetRequiredService<IAppLogger>().Info("NumberingPlugin запущен.");

        Instance = host;
    }

    public void ShowOrActivateWindow(UIApplication uiApp)
    {
        if (_window is null || !PresentationSource.FromVisual(_window)?.IsDisposed == false)
        {
            _window = _serviceProvider.GetRequiredService<MainWindow>();
        }

        new WindowInteropHelper(_window)
        {
            Owner = uiApp.MainWindowHandle
        };

        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        if (!_window.IsVisible)
        {
            _window.Show();
            _window.RefreshOnActivate();
        }
        else
        {
            _window.RefreshOnActivate();
        }

        _window.Activate();
    }

    public IAppLogger GetLogger() => _serviceProvider.GetRequiredService<IAppLogger>();

    public static void Stop()
    {
        Instance?.Dispose();
        Instance = null;
    }

    public void Dispose()
    {
        try
        {
            if (_window is not null)
            {
                _window.AllowClose = true;
                _window.Close();
                _window = null;
            }
        }
        catch
        {
            // Игнорируем ошибки закрытия окна при завершении Revit.
        }

        _eventsBridge.Detach();
        _eventQueue.Dispose();
        _serviceProvider.Dispose();
    }
}
