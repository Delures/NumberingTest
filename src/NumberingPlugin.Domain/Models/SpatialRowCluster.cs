namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Один горизонтальный ряд элементов в пределах заданной полосы ряда (AnchorYMm .. BandBottomYMm).
/// </summary>
public sealed record SpatialRowCluster(
    int RowIndex,
    double AnchorYMm,
    double BandBottomYMm,
    IReadOnlyList<ElementSnapshot> Elements);

/// <summary>
/// Результат кластеризации элементов одного уровня по рядам и списка неразмещенных элементов.
/// </summary>
public sealed record SpatialLevelClustering(
    IReadOnlyList<SpatialRowCluster> Rows,
    IReadOnlyList<ElementSnapshot> Unpositioned);
