namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Слой 2D-геометрии предпросмотра для одного уровня модели.
/// </summary>
public sealed record LevelPreviewLayer(
    long? LevelId,
    string LevelName,
    double ElevationMm,
    double MinXMm,
    double MaxXMm,
    double MinYMm,
    double MaxYMm,
    int RowCount,
    int ElementCount,
    IReadOnlyList<PreviewSegment2D> Segments);
