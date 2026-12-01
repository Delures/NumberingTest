using System.ComponentModel;
using System.Windows;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.UI.Views;

/// <summary>
/// Code-behind главного окна: привязывает MainViewModel, транслирует события ViewModel
/// (ApplyCompleted, SummaryRequested, ErrorNotification) в оконные диалоги и управляет
/// жизненным циклом — закрытие пользователем сворачивается в Hide, настоящее закрытие
/// разрешает только PluginHost через <see cref="AllowClose"/>.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _isLoadedOnce;

    /// <summary>
    /// true — окно можно закрыть по-настоящему (при остановке плагина);
    /// false (по умолчанию) — закрытие перехватывается и заменяется скрытием окна.
    /// </summary>
    public bool AllowClose { get; set; }

    /// <summary>Создает окно: назначает DataContext, подписывается на события ViewModel и Loaded.</summary>
    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.ApplyCompleted += OnApplyCompleted;
        _viewModel.SummaryRequested += OnApplyCompleted;
        _viewModel.ErrorNotification += OnErrorNotification;
        Loaded += OnWindowLoaded;
    }

    /// <summary>
    /// Повторно активирует окно: восстанавливает флаг видимости для предпросмотра сетки
    /// и перечитывает активную категорию — данные в модели могли измениться, пока окно было скрыто.
    /// </summary>
    public void RefreshOnActivate()
    {
        _viewModel.OnWindowShown();
        if (_isLoadedOnce)
        {
            _ = _viewModel.ReloadActiveCategoryAsync();
        }
    }

    /// <summary>Однократно инициализирует ViewModel при первом отображении окна.</summary>
    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isLoadedOnce)
        {
            return;
        }

        _isLoadedOnce = true;
        await _viewModel.InitializeAsync();
    }

    /// <summary>
    /// При закрытии сохраняет настройки. Если <see cref="AllowClose"/> не выставлен —
    /// отменяет закрытие, уведомляет ViewModel об очистке предпросмотра и скрывает окно
    /// (ViewModel остается жив для повторного открытия).
    /// При настоящем закрытии отписывается от событий и освобождает ViewModel.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        _viewModel.PersistSettings();

        if (!AllowClose)
        {
            e.Cancel = true;
            _viewModel.OnWindowHidden();
            Hide();
            return;
        }

        _viewModel.ApplyCompleted -= OnApplyCompleted;
        _viewModel.SummaryRequested -= OnApplyCompleted;
        _viewModel.ErrorNotification -= OnErrorNotification;
        _viewModel.Dispose();
        base.OnClosing(e);
    }

    /// <summary>Показывает модальное окно сводки по результату применения нумерации.</summary>
    private void OnApplyCompleted(object? sender, ApplyResult result)
    {
        var summary = new ApplySummaryWindow(result)
        {
            Owner = this
        };
        summary.ShowDialog();
    }

    /// <summary>Показывает предупреждение MessageBox от имени окна.</summary>
    private void OnErrorNotification(object? sender, string message)
    {
        MessageBox.Show(this, message, "Нумерация элементов", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
