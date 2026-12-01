namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Семантический тип отрезка предпросмотра сетки и маршрута нумерации во вьюпорте.
/// </summary>
public enum PreviewLineKind
{
    RowBandTop = 0,
    RowBandBottom = 1,
    RowBandSide = 2,
    OrderPathInRow = 3,
    OrderPathRowJump = 4,
    OrderArrow = 5,
    MarkerStart = 6,
    MarkerNormal = 7,
    MarkerConflict = 8,
    MarkerReadOnly = 9
}
