namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Один горизонтальный ряд регулярной сетки сортировки уровня (только ряды, где есть элементы).
/// </summary>
/// <param name="RowIndex">Индекс ряда сетки сверху вниз (0 — самый верхний; индексы могут быть с пропусками).</param>
/// <param name="TopY">Верхняя граница ряда сетки в миллиметрах.</param>
/// <param name="BottomY">Нижняя граница ряда сетки в миллиметрах.</param>
/// <param name="Elements">Элементы ряда, уже отсортированные слева направо (по столбцам, внутри столбца — по расстоянию от левого верхнего угла, затем по Id).</param>
public sealed record GridRowCluster(
    int RowIndex,
    double TopY,
    double BottomY,
    IReadOnlyList<ElementSnapshot> Elements);

/// <summary>
/// Разбиение элементов уровня на регулярную сетку: ряды сверху вниз, столбцы слева направо,
/// плюс габариты области и отдельный список элементов без координат.
/// </summary>
/// <param name="MinX">Минимальная X (мм) позиционированных элементов — левая граница сетки.</param>
/// <param name="MaxX">Максимальная X (мм) позиционированных элементов.</param>
/// <param name="MinY">Минимальная Y (мм) позиционированных элементов.</param>
/// <param name="MaxY">Максимальная Y (мм) позиционированных элементов — верхняя граница сетки.</param>
/// <param name="Rows">Ряды сетки (только непустые) в порядке обхода сверху вниз.</param>
/// <param name="ColumnXs">X-координаты внутренних вертикальных границ столбцов (мм).</param>
/// <param name="Unpositioned">Элементы уровня без координат, отсортированные по Id.</param>
public sealed record SpatialGridLevel(
    double MinX,
    double MaxX,
    double MinY,
    double MaxY,
    IReadOnlyList<GridRowCluster> Rows,
    IReadOnlyList<double> ColumnXs,
    IReadOnlyList<ElementSnapshot> Unpositioned);
