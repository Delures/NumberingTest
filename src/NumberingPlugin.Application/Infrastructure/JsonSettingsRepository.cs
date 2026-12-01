using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Infrastructure;

/// <summary>
/// Хранит настройки плагина в отдельном JSON-файле пользователя (%AppData%\NumberingPlugin\settings.json).
/// Использует атомарную запись через временный файл и резервное копирование при повреждении JSON.
/// </summary>
public sealed class JsonSettingsRepository : ISettingsRepository
{
    private static readonly JsonSerializerSettings SerializerSettings = new()
    {
        Formatting = Formatting.Indented,
        Converters = { new StringEnumConverter() }
    };

    private readonly string _filePath;
    private readonly IAppLogger _logger;
    private readonly object _sync = new();

    public JsonSettingsRepository(IAppLogger logger, string? filePath = null)
    {
        _logger = logger;
        _filePath = string.IsNullOrWhiteSpace(filePath)
            ? GetDefaultFilePath()
            : filePath!;
    }

    public static string GetDefaultFilePath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "NumberingPlugin", "settings.json");
    }

    public PluginSettings Load()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(_filePath))
                {
                    return new PluginSettings();
                }

                string json = File.ReadAllText(_filePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(json))
                {
                    return new PluginSettings();
                }

                var settings = JsonConvert.DeserializeObject<PluginSettings>(json, SerializerSettings);
                if (settings is null)
                {
                    return new PluginSettings();
                }

                settings.Categories = new Dictionary<string, CategorySettings>(
                    settings.Categories ?? new Dictionary<string, CategorySettings>(),
                    StringComparer.OrdinalIgnoreCase);

                if (settings.RowToleranceMm < 0)
                {
                    settings.RowToleranceMm = 500.0;
                }

                if (settings.StartNumber < 1)
                {
                    settings.StartNumber = 1;
                }

                return settings;
            }
            catch (Exception ex)
            {
                _logger.Error($"Не удалось загрузить настройки из '{_filePath}'. Будут применены значения по умолчанию.", ex);
                TryBackupCorruptFile();
                return new PluginSettings();
            }
        }
    }

    public void Save(PluginSettings settings)
    {
        lock (_sync)
        {
            try
            {
                string? directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = JsonConvert.SerializeObject(settings, SerializerSettings);
                string tempPath = _filePath + ".tmp";
                File.WriteAllText(tempPath, json, Encoding.UTF8);

#if NET5_0_OR_GREATER
                File.Move(tempPath, _filePath, overwrite: true);
#else
                File.Copy(tempPath, _filePath, overwrite: true);
                File.Delete(tempPath);
#endif
            }
            catch (Exception ex)
            {
                _logger.Error($"Не удалось сохранить настройки в '{_filePath}'.", ex);
            }
        }
    }

    private void TryBackupCorruptFile()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            string backupPath = $"{_filePath}.corrupt.{DateTime.Now:yyyyMMddHHmmss}.bak";
            File.Copy(_filePath, backupPath, overwrite: true);
        }
        catch
        {
            // Игнорируем ошибку резервного копирования, чтобы не падать при сбое диска.
        }
    }
}
