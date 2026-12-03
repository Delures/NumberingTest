using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services.Preview;

/// <summary>Ступени прогрессивного упрощения сцены при нехватке бюджета сегментов.</summary>
internal enum PreviewDetailLevel
{
    FullWithLabels = 0,
    FullNoLabels = 1,
    CompactMarkers = 2,
    BandsAndPath = 3,
    BandsOnly = 4,
    TruncatedBands = 5
}

/// <summary>Симметричные вертикальные границы полосы одного ряда (осевая линия и верхняя/нижняя границы допуска).</summary>
internal readonly record struct PreviewBandGeometry(double CenterYMm, double TopYMm, double BottomYMm);

/// <summary>Позиционированный элемент в окончательном порядке нумерации с индексом своего ряда.</summary>
internal readonly record struct PreviewOrderedElement(
    PlannedElementNumber Planned,
    int RowIndex,
    Point3D Position);

/// <summary>Вычисленные границы полос рядов, сетки столбцов и общего габарита слоя уровня.</summary>
internal readonly record struct PreviewLayerBounds(
    double BandLeftX,
    double BandRightX,
    double GridTopY,
    double GridBottomY,
    double LayerMinX,
    double LayerMaxX,
    double LayerMinY,
    double LayerMaxY);

/// <summary>Адаптивные размеры маркеров и векторных цифр для конкретного слоя уровня.</summary>
internal readonly record struct PreviewSizing(
    double MarkerRadiusMm,
    double StartOuterRadiusMm,
    double DigitHeightMm,
    double DigitWidthMm,
    double DigitSpacingMm);

/// <summary>Точные счетчики сегментов по категориям графики для оценки бюджета детализации.</summary>
internal readonly record struct PreviewSegmentBudget(
    int SolidBands,
    int DetailedBands,
    int Columns,
    int SolidPath,
    int DetailedPath,
    int Arrows,
    int DiamondMarkers,
    int CrossMarkers,
    int Labels)
{
    /// <summary>Суммирует счетчики сегментов двух бюджетов.</summary>
    public static PreviewSegmentBudget operator +(PreviewSegmentBudget a, PreviewSegmentBudget b) => new(
        a.SolidBands + b.SolidBands,
        a.DetailedBands + b.DetailedBands,
        a.Columns + b.Columns,
        a.SolidPath + b.SolidPath,
        a.DetailedPath + b.DetailedPath,
        a.Arrows + b.Arrows,
        a.DiamondMarkers + b.DiamondMarkers,
        a.CrossMarkers + b.CrossMarkers,
        a.Labels + b.Labels);
}

/// <summary>Предварительно вычисленные геометрические данные и бюджет сегментов одного уровня.</summary>
internal sealed record PreparedPreviewLevel(
    long? LevelId,
    string LevelName,
    double ElevationMm,
    int RowCount,
    PreviewBandGeometry[] Bands,
    List<PreviewOrderedElement> OrderedElements,
    double[] ColumnXs,
    PreviewLayerBounds Bounds,
    PreviewSizing Sizing,
    PreviewSegmentBudget Budget);

/// <summary>Результат выбора ступени детализации сцены с пояснением при упрощении.</summary>
internal readonly record struct PreviewDetailSelection(
    PreviewDetailLevel DetailLevel,
    bool IsSimplified,
    string? SimplificationNote);
