using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;
using NumberingPlugin.Revit.Commands;
using NumberingPlugin.Revit.DependencyInjection;
using NumberingPlugin.Revit.Services;

namespace NumberingPlugin.Revit;

/// <summary>
/// Точка входа плагина (IExternalApplication): при запуске Revit стартует <see cref="PluginHost"/>,
/// создает панель ленты «Нумерация» с кнопкой команды и регистрирует AssemblyResolver (только net48).
/// </summary>
public sealed class App : IExternalApplication
{
    private const string PanelName = "Нумерация";
    private const string ButtonName = "OpenNumberingWindow";

    /// <summary>
    /// Вызывается Revit при загрузке плагина. Любая ошибка инициализации показывается
    /// в TaskDialog и возвращает Failed — Revit отключит плагин, но не упадет сам.
    /// </summary>
    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
#if NETFRAMEWORK
            AssemblyResolver.Register();
#endif
            PluginHost.Start(application);

            RibbonPanel panel = GetOrCreateRibbonPanel(application, PanelName);
            string assemblyPath = Assembly.GetExecutingAssembly().Location;

            var buttonData = new PushButtonData(
                ButtonName,
                "Нумерация\nэлементов",
                assemblyPath,
                typeof(OpenNumberingCommand).FullName!)
            {
                ToolTip = "Открывает окно нумерации стен, дверей, окон и помещений по шаблону."
            };

            if (panel.AddItem(buttonData) is PushButton button)
            {
                button.Image = CreateBadgeIcon(16);
                button.LargeImage = CreateBadgeIcon(32);
            }

            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            TaskDialog.Show("Нумерация элементов", $"Не удалось инициализировать плагин:\n{ex.Message}");
            return Result.Failed;
        }
    }

    /// <summary>Вызывается при завершении Revit: останавливает PluginHost и снимает перехват загрузки сборок.</summary>
    public Result OnShutdown(UIControlledApplication application)
    {
        PluginHost.Stop();
#if NETFRAMEWORK
        AssemblyResolver.Unregister();
#endif
        return Result.Succeeded;
    }

    /// <summary>Ищет панель ленты по имени и возвращает ее; если панели нет — создает новую.</summary>
    private static RibbonPanel GetOrCreateRibbonPanel(UIControlledApplication application, string panelName)
    {
        IList<RibbonPanel> existing = application.GetRibbonPanels();
        for (int i = 0; i < existing.Count; i++)
        {
            if (string.Equals(existing[i].Name, panelName, StringComparison.OrdinalIgnoreCase))
            {
                return existing[i];
            }
        }

        return application.CreateRibbonPanel(panelName);
    }

    /// <summary>
    /// Программно рисует иконку кнопки: синий скругленный квадрат с надписью «#1».
    /// WPF-рендеринг вместо PNG-ресурсов — не нужны отдельные файлы под каждую версию Revit.
    /// </summary>
    private static BitmapSource CreateBadgeIcon(int size)
    {
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
        {
            var bgBrush = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            bgBrush.Freeze();
            dc.DrawRoundedRectangle(bgBrush, null, new Rect(1, 1, size - 2, size - 2), size * 0.2, size * 0.2);

            var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var text = new FormattedText(
                "#1",
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                typeface,
                size * 0.45,
                Brushes.White,
                1.0);

            double x = (size - text.Width) * 0.5;
            double y = (size - text.Height) * 0.5;
            dc.DrawText(text, new Point(x, y));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
