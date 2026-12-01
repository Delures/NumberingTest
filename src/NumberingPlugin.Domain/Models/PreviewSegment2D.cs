namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Плоский отрезок предпросмотра в плоскости уровня (координаты X/Y в миллиметрах).
/// </summary>
public readonly record struct PreviewSegment2D(
    double StartXMm,
    double StartYMm,
    double EndXMm,
    double EndYMm,
    PreviewLineKind Kind);
