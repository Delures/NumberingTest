using System.IO;
using NumberingPlugin.Application.Infrastructure;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Tests.Fakes;

namespace NumberingPlugin.Tests.Application;

public sealed class JsonSettingsRepositoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _settingsPath;

    public JsonSettingsRepositoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "NumberingPluginTests_" + Guid.NewGuid().ToString("N"));
        _settingsPath = Path.Combine(_tempDir, "settings.json");
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllSettingsIncludingPerCategoryTemplates()
    {
        var logger = new FakeAppLogger();
        var repo = new JsonSettingsRepository(logger, _settingsPath);

        var settings = new PluginSettings
        {
            LastCategoryKey = "Rooms",
            ConflictResolutionMode = ConflictResolutionMode.AllowDuplicates,
            ColumnWidthMm = 1200,
            RowHeightMm = 750,
            StartNumber = 10,
            Categories =
            {
                ["Doors"] = new CategorySettings { Template = "Д-{Уровень}-{N:3}" },
                ["Rooms"] = new CategorySettings { Template = "П-{Уровень}.{N:2}" }
            }
        };

        repo.Save(settings);
        var loaded = repo.Load();

        Assert.Equal("Rooms", loaded.LastCategoryKey);
        Assert.Equal(ConflictResolutionMode.AllowDuplicates, loaded.ConflictResolutionMode);
        Assert.Equal(1200, loaded.ColumnWidthMm);
        Assert.Equal(750, loaded.RowHeightMm);
        Assert.Equal(10, loaded.StartNumber);
        Assert.Equal("П-{Уровень}.{N:2}", loaded.Categories["rooms"].Template);
        Assert.Empty(logger.Errors);
    }

    [Fact]
    public void Load_CorruptJson_LogsErrorBacksUpFileAndReturnsDefaults()
    {
        Directory.CreateDirectory(_tempDir);
        File.WriteAllText(_settingsPath, "{ invalid json !!!");

        var logger = new FakeAppLogger();
        var repo = new JsonSettingsRepository(logger, _settingsPath);

        var loaded = repo.Load();

        Assert.Equal("Doors", loaded.LastCategoryKey);
        Assert.Single(logger.Errors);
        Assert.NotEmpty(Directory.GetFiles(_tempDir, "*.bak"));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
