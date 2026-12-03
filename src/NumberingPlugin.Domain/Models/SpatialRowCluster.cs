namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Один горизонтальный ряд элементов в пределах заданной полосы ряда (от <paramref name="AnchorYMm"/> вниз до <paramref name="BandBottomYMm"/>).
/// </summary>
/// <param name="RowIndex">Порядковый индекс ряда внутри уровня (0 — самый верхний ряд).</param>
/// <param name="AnchorYMm">Координата Y (в миллиметрах) самого верхнего элемента ряда, задающая верхнюю границу полосы.</param>
/// <param name="BandBottomYMm">Фактическая нижняя граница отсечения полосы ряда в миллиметрах (<c>max(lastElementY - rowToleranceMm, AnchorYMm - rowToleranceMm * 2)</c>), ниже которой следующий элемент открывает новый ряд.</param>
/// <param name="Elements">Элементы ряда, уже отсортированные слева направо (по возрастанию X).</param>
public sealed record SpatialRowCluster(
    int RowIndex,
    double AnchorYMm,
    double BandBottomYMm,
    IReadOnlyList<ElementSnapshot> Elements);

/// <summary>
/// Результат кластеризации элементов одного уровня по горизонтальным полосам рядов и отдельного списка неразмещенных элементов.
/// </summary>
/// <param name="Rows">Полосы рядов в порядке обхода сверху вниз (Y по убыванию).</param>
/// <param name="Unpositioned">Элементы уровня без координат, отсортированные по Id и вынесенные в конец нумерации уровня.</param>
public sealed record SpatialLevelClustering(
    IReadOnlyList<SpatialRowCluster> Rows,
    IReadOnlyList<ElementSnapshot> Unpositioned);
