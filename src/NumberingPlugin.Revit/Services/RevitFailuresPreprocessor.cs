using Autodesk.Revit.DB;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Подавляет диалоговые предупреждения Revit (например, о дублировании Mark/Номер)
/// во время массовой транзакции и собирает их для итоговой сводки.
/// </summary>
internal sealed class RevitFailuresPreprocessor : IFailuresPreprocessor
{
    private readonly Dictionary<string, int> _warningCounts = new(StringComparer.Ordinal);

    /// <summary>Список подавленных предупреждений; повторения сворачиваются в «текст (×N)».</summary>
    public IReadOnlyList<string> GetAggregatedWarnings()
    {
        var list = new List<string>(_warningCounts.Count);
        foreach (var pair in _warningCounts)
        {
            list.Add(pair.Value > 1 ? $"{pair.Key} (×{pair.Value})" : pair.Key);
        }

        return list;
    }

    /// <summary>
    /// Callback Revit при коммите транзакции: предупреждения (Warning) удаляются через DeleteWarning
    /// и подсчитываются по тексту, ошибки проходят дальше без изменений (Continue).
    /// Экземпляр создается на одну транзакцию — счетчики не переиспользуются.
    /// </summary>
    public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
    {
        IList<FailureMessageAccessor> messages = failuresAccessor.GetFailureMessages();
        for (int i = 0; i < messages.Count; i++)
        {
            FailureMessageAccessor msg = messages[i];
            if (msg.GetSeverity() == FailureSeverity.Warning)
            {
                string text = (msg.GetDescriptionText() ?? "Предупреждение Revit").Trim();
                _warningCounts.TryGetValue(text, out int count);
                _warningCounts[text] = count + 1;
                failuresAccessor.DeleteWarning(msg);
            }
        }

        return FailureProcessingResult.Continue;
    }
}
