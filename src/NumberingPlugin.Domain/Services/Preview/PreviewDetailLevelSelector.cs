namespace NumberingPlugin.Domain.Services.Preview;

/// <summary>
/// Выбирает максимальную из 6 ступеней детализации сцены предпросмотра,
/// суммарное число сегментов которой укладывается в заданный бюджет.
/// </summary>
internal static class PreviewDetailLevelSelector
{
    /// <summary>Выбирает ступень детализации и формирует пояснительный текст при упрощении.</summary>
    public static PreviewDetailSelection Select(int budget, PreviewSegmentBudget totals)
    {
        int fullDetailedBase =
            totals.DetailedBands +
            totals.Columns +
            totals.DetailedPath +
            totals.Arrows +
            totals.DiamondMarkers;

        if (fullDetailedBase + totals.Labels <= budget)
        {
            return new PreviewDetailSelection(PreviewDetailLevel.FullWithLabels, false, null);
        }

        if (fullDetailedBase <= budget)
        {
            return new PreviewDetailSelection(
                PreviewDetailLevel.FullNoLabels,
                true,
                "Сетка упрощена: скрыты подписи номеров (много элементов)");
        }

        if (totals.SolidBands + totals.SolidPath + totals.CrossMarkers <= budget)
        {
            return new PreviewDetailSelection(
                PreviewDetailLevel.CompactMarkers,
                true,
                "Сетка упрощена: без стрелок и подписей (много элементов)");
        }

        if (totals.SolidBands + totals.SolidPath <= budget)
        {
            return new PreviewDetailSelection(
                PreviewDetailLevel.BandsAndPath,
                true,
                "Сетка упрощена: только полосы и маршрут (много элементов)");
        }

        if (totals.SolidBands <= budget)
        {
            return new PreviewDetailSelection(
                PreviewDetailLevel.BandsOnly,
                true,
                "Сетка упрощена: только полосы рядов (много элементов)");
        }

        return new PreviewDetailSelection(
            PreviewDetailLevel.TruncatedBands,
            true,
            "Сетка упрощена: показана часть рядов (много элементов)");
    }
}
