using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services.Preview;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Строит детерминированную сцену предпросмотра регулярной сетки (ячейки по рядам и столбцам),
/// маршрута нумерации, маркеров и векторных номеров элементов с прогрессивным упрощением под заданный бюджет.
/// </summary>
/// <remarks>
/// Чтобы предпросмотр оставался отзывчивым на больших моделях и гарантированно помещался в 16-битный
/// <c>IndexBuffer</c> DirectContext3D, при превышении бюджета <c>maxTotalSegments</c> последовательно
/// отключаются тяжелые детали в 6 ступеней:
/// 1) FullWithLabels — сплошные линии ячеек сетки, вертикальные столбцы и рамка, маршрут с пунктирными переносами и стрелками, ромбы с перекрестием и векторные номера 1, 2, 3...;
/// 2) FullNoLabels — то же без векторных номеров;
/// 3) CompactMarkers — только ячейки сетки и сплошной маршрут без стрелок, кресты вместо ромбов;
/// 4) BandsAndPath — ячейки сетки и сплошной маршрут без маркеров;
/// 5) BandsOnly — только ячейки сетки рядов;
/// 6) TruncatedBands — только верхние границы части рядов до исчерпания бюджета.
/// </remarks>
public sealed class ViewportPreviewBuilder : IViewportPreviewBuilder
{
    /// <summary>Бюджет сегментов по умолчанию (до 24 000 вершин — с большим запасом под 65 535 лимит 16-битного буфера).</summary>
    public const int DefaultMaxTotalSegments = 12_000;

    private readonly PreviewLevelLayoutCalculator _layoutCalculator;

    /// <summary>Создает построитель, использующий тот же <see cref="ISpatialSorter"/>, что и планировщик нумерации.</summary>
    public ViewportPreviewBuilder(ISpatialSorter spatialSorter)
    {
        _layoutCalculator = new PreviewLevelLayoutCalculator(spatialSorter);
    }

    /// <summary>
    /// Строит 2D-сцену предпросмотра по уровням с автоматическим подбором уровня детализации под <paramref name="maxTotalSegments"/>.
    /// </summary>
    /// <param name="plan">План нумерации (учитываются только элементы с координатами).</param>
    /// <param name="columnWidthMm">Ширина столбца сетки в миллиметрах.</param>
    /// <param name="rowHeightMm">Высота ряда сетки в миллиметрах.</param>
    /// <param name="maxTotalSegments">Верхний предел числа отрезков в итоговой сцене (минимум 1).</param>
    /// <returns>Готовая сцена предпросмотра или <see cref="ViewportPreviewScene.Empty"/>.</returns>
    public ViewportPreviewScene Build(
        NumberingPlan plan,
        double columnWidthMm,
        double rowHeightMm,
        int maxTotalSegments = DefaultMaxTotalSegments)
    {
        if (plan.Items.Count == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        int budget = Math.Max(1, maxTotalSegments);

        List<PreparedPreviewLevel> preparedLevels = _layoutCalculator.PrepareLevels(plan.Items, columnWidthMm, rowHeightMm);
        if (preparedLevels.Count == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        PreviewSegmentBudget totalBudget = default;
        for (int i = 0; i < preparedLevels.Count; i++)
        {
            totalBudget += preparedLevels[i].Budget;
        }

        PreviewDetailSelection selection = PreviewDetailLevelSelector.Select(budget, totalBudget);

        var layers = new List<LevelPreviewLayer>(preparedLevels.Count);
        int totalEmitted = 0;

        for (int i = 0; i < preparedLevels.Count; i++)
        {
            if (selection.DetailLevel == PreviewDetailLevel.TruncatedBands && totalEmitted >= budget)
            {
                break;
            }

            int remainingBudget = budget - totalEmitted;
            var layer = PreviewLayerSegmentEmitter.EmitLayer(
                preparedLevels[i],
                selection.DetailLevel,
                remainingBudget);

            if (layer.Segments.Count > 0)
            {
                layers.Add(layer);
                totalEmitted += layer.Segments.Count;
            }
        }

        if (layers.Count == 0 || totalEmitted == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        return new ViewportPreviewScene(
            layers,
            totalEmitted,
            budget,
            selection.IsSimplified,
            selection.SimplificationNote);
    }
}
