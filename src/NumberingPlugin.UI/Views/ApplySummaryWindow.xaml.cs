using System.Windows;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.Views;

public partial class ApplySummaryWindow : Window
{
    public ApplySummaryWindow(ApplyResult result)
    {
        InitializeComponent();

        StatsTextBlock.Text =
            $"Обновлено: {result.UpdatedCount}   |   Пропущено: {result.Skipped.Count}   |   Предупреждений подавлено: {result.SuppressedWarnings.Count}   |   Время: {result.ElapsedMs} мс";

        SkippedTab.Header = $"Пропущенные элементы ({result.Skipped.Count})";
        SkippedGrid.ItemsSource = result.Skipped;

        WarningsTab.Header = $"Подавленные предупреждения ({result.SuppressedWarnings.Count})";
        WarningsList.ItemsSource = result.SuppressedWarnings.Count > 0
            ? result.SuppressedWarnings
            : new[] { "Предупреждения отсутствуют." };
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
