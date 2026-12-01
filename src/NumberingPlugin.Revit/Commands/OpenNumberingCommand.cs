using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using NumberingPlugin.Revit.DependencyInjection;

namespace NumberingPlugin.Revit.Commands;

/// <summary>
/// Команда кнопки ленты: открывает окно нумерации или активирует уже открытое.
/// Режим Manual — команда не модифицирует модель; запись выполняется позже
/// через транзакции внутри ExternalEvent.
/// </summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class OpenNumberingCommand : IExternalCommand
{
    /// <summary>
    /// Выполняется в основном потоке Revit при нажатии кнопки.
    /// Если PluginHost не инициализирован (сбой OnStartup), возвращает Failed с пояснением.
    /// </summary>
    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            if (PluginHost.Instance is null)
            {
                message = "Плагин нумерации не инициализирован.";
                return Result.Failed;
            }

            PluginHost.Instance.ShowOrActivateWindow(commandData.Application);
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            PluginHost.Instance?.GetLogger().Error("Ошибка открытия окна нумерации.", ex);
            message = $"Не удалось открыть окно нумерации: {ex.Message}";
            return Result.Failed;
        }
    }
}
