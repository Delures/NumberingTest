using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.ViewModels;

public sealed class ApplySummaryViewModel
{
    public string StatsText { get; }
    public string SkippedHeader { get; }
    public string WarningsHeader { get; }
    public IReadOnlyList<SkippedElementInfo> Skipped { get; }
    public IReadOnlyList<string> Warnings { get; }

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
