using System.ComponentModel;
using System.Windows;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.UI.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private bool _isLoadedOnce;

    public bool AllowClose { get; set; }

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

    public void RefreshOnActivate()
    {
        if (_isLoadedOnce)
        {
            _ = _viewModel.ReloadActiveCategoryAsync();
        }
    }

    private async void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (_isLoadedOnce)
        {
            return;
        }

        _isLoadedOnce = true;
        await _viewModel.InitializeAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _viewModel.PersistSettings();

        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        _viewModel.ApplyCompleted -= OnApplyCompleted;
        _viewModel.SummaryRequested -= OnApplyCompleted;
        _viewModel.ErrorNotification -= OnErrorNotification;
        _viewModel.Dispose();
        base.OnClosing(e);
    }

    private void OnApplyCompleted(object? sender, ApplyResult result)
    {
        var summary = new ApplySummaryWindow(result)
        {
            Owner = this
        };
        summary.ShowDialog();
    }

    private void OnErrorNotification(object? sender, string message)
    {
        MessageBox.Show(this, message, "Нумерация элементов", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}
