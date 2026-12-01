using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Данные для окна сводки: превращает ApplyResult в готовые к отображению тексты и списки.
/// </summary>
public sealed class ApplySummaryViewModel
{
    /// <summary>Строка статистики: обновлено | пропущено | подавлено предупреждений | время.</summary>
    public string StatsText { get; }

    /// <summary>Заголовок секции пропусков с количеством.</summary>
    public string SkippedHeader { get; }

    /// <summary>Заголовок секции предупреждений с количеством.</summary>
    public string WarningsHeader { get; }

    /// <summary>Пропущенные элементы (Id, имя, причина) для таблицы.</summary>
    public IReadOnlyList<SkippedElementInfo> Skipped { get; }

    /// <summary>Подавленные предупреждения; при пустом списке — заглушка «Предупреждения отсутствуют.».</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Формирует отображаемые свойства из результата записи.</summary>
    public ApplySummaryViewModel(ApplyResult result)
    {
        StatsText =
            $"Обновлено: {result.UpdatedCount}   |   Пропущено: {result.Skipped.Count}   |   Предупреждений подавлено: {result.SuppressedWarnings.Count}   |   Время: {result.ElapsedMs} мс";

        SkippedHeader = $"Пропущенные элементы ({result.Skipped.Count})";
        Skipped = result.Skipped;

        WarningsHeader = $"Подавленные предупреждения ({result.SuppressedWarnings.Count})";
        Warnings = result.SuppressedWarnings.Count > 0
            ? result.SuppressedWarnings
            : new[] { "Предупреждения отсутствуют." };
    }
}
