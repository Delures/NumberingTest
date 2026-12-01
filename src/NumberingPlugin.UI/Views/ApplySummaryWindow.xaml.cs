using System.Windows;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.UI.ViewModels;

namespace NumberingPlugin.UI.Views;

/// <summary>
/// Окно сводки результата применения: статистика, список пропущенных элементов
/// и подавленные предупреждения Revit. DataContext собирается из ApplyResult.
/// </summary>
public partial class ApplySummaryWindow : Window
{
    /// <summary>Создает окно сводки по результату записи.</summary>
    public ApplySummaryWindow(ApplyResult result)
    {
        InitializeComponent();
        DataContext = new ApplySummaryViewModel(result);
    }

    /// <summary>Обработчик кнопки «Закрыть».</summary>
    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
