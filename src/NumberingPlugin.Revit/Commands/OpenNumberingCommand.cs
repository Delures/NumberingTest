using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using NumberingPlugin.Revit.DependencyInjection;

namespace NumberingPlugin.Revit.Commands;

[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class OpenNumberingCommand : IExternalCommand
{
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
