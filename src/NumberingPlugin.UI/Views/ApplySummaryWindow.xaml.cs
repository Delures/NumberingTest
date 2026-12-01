using System.Windows;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.UI.Views;

public partial class ApplySummaryWindow : Window
{
    public ApplySummaryWindow(ApplyResult result)
    {
        InitializeComponent();
        DataContext = new ApplySummaryViewModel(result);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
