using System.Windows.Controls;

namespace NumberingPlugin.UI.Views.Controls;

/// <summary>
/// Шапка главного окна: активный документ Revit, выбор категории, кнопка обновления и баннер предупреждения.
/// </summary>
public partial class DocumentHeaderBar : UserControl
{
    /// <summary>Инициализирует компонент шапки документа.</summary>
    public DocumentHeaderBar()
    {
        InitializeComponent();
    }
}
