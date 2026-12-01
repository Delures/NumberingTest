using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт хранения настроек плагина (персистентность между сеансами).
/// </summary>
public interface ISettingsRepository
{
    /// <summary>Загружает настройки; поведение при отсутствии/повреждении хранилища определяет реализация (обычно — значения по умолчанию).</summary>
    PluginSettings Load();

    /// <summary>Сохраняет настройки, перезаписывая предыдущие.</summary>
    void Save(PluginSettings settings);
}
