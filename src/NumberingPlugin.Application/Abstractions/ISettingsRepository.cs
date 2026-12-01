using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Abstractions;

public interface ISettingsRepository
{
    PluginSettings Load();
    void Save(PluginSettings settings);
}
