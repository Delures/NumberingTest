using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Tests.Fakes;

internal sealed class InMemorySettingsRepository : ISettingsRepository
{
    public PluginSettings Current { get; set; } = new();
    public int SaveCount { get; private set; }

    public PluginSettings Load() => Current.Clone();

    public void Save(PluginSettings settings)
    {
        Current = settings.Clone();
        SaveCount++;
    }
}