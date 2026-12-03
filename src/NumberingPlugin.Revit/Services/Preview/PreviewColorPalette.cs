using Autodesk.Revit.DB;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Revit.Services.Preview;

/// <summary>Создает палитру цветов DirectContext3D для всех типов отрезков <see cref="PreviewLineKind"/>.</summary>
internal static class PreviewColorPalette
{
    /// <summary>Создает разовую палитру из 12 непрозрачных цветов (<c>transparency = 0</c>).</summary>
    public static ColorWithTransparency[] Create()
    {
        var palette = new ColorWithTransparency[12];

        // Все линии сетки (верх/низ ряда, боковые ограничители и столбцы) — один сплошной синий цвет,
        // чтобы сетка читалась как обычные прямоугольные ячейки без «разноцветных» и осевых линий.
        var gridLine = new ColorWithTransparency(59, 130, 246, 0);
        palette[(int)PreviewLineKind.RowBandTop] = gridLine;
        palette[(int)PreviewLineKind.RowBandBottom] = gridLine;
        palette[(int)PreviewLineKind.RowBandSide] = gridLine;
        palette[(int)PreviewLineKind.GridColumn] = gridLine;

        palette[(int)PreviewLineKind.OrderPathInRow] = new ColorWithTransparency(234, 88, 12, 0);
        palette[(int)PreviewLineKind.OrderPathRowJump] = new ColorWithTransparency(249, 115, 22, 0);
        palette[(int)PreviewLineKind.OrderArrow] = new ColorWithTransparency(194, 65, 12, 0);
        palette[(int)PreviewLineKind.MarkerStart] = new ColorWithTransparency(22, 163, 74, 0);
        palette[(int)PreviewLineKind.MarkerNormal] = new ColorWithTransparency(15, 118, 110, 0);
        palette[(int)PreviewLineKind.MarkerConflict] = new ColorWithTransparency(220, 38, 38, 0);
        palette[(int)PreviewLineKind.MarkerReadOnly] = new ColorWithTransparency(217, 119, 6, 0);
        palette[(int)PreviewLineKind.OrderLabel] = new ColorWithTransparency(15, 23, 42, 0);
        return palette;
    }
}
