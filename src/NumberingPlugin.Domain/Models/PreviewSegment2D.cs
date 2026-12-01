namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Плоский отрезок предпросмотра в плоскости уровня (координаты X/Y в миллиметрах).
/// </summary>
/// <param name="StartXMm">Координата X начала отрезка в миллиметрах.</param>
/// <param name="StartYMm">Координата Y начала отрезка в миллиметрах.</param>
/// <param name="EndXMm">Координата X конца отрезка в миллиметрах.</param>
/// <param name="EndYMm">Координата Y конца отрезка в миллиметрах.</param>
/// <param name="Kind">Семантический тип отрезка (полоса ряда, маршрут, стрелка или маркер).</param>
public readonly record struct PreviewSegment2D(
    double StartXMm,
    double StartYMm,
    double EndXMm,
    double EndYMm,
    PreviewLineKind Kind);
