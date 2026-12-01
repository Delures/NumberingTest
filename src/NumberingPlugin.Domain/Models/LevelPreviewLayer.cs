namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Слой 2D-геометрии предпросмотра для одного уровня модели.
/// </summary>
/// <param name="LevelId">Идентификатор уровня (Revit ElementId в виде long); null для элементов без привязки к уровню.</param>
/// <param name="LevelName">Отображаемое имя уровня.</param>
/// <param name="ElevationMm">Отметка уровня в миллиметрах (для размещения в 3D-виде и запасного расчета высоты).</param>
/// <param name="MinXMm">Минимальная координата X габаритного прямоугольника слоя в миллиметрах.</param>
/// <param name="MaxXMm">Максимальная координата X габаритного прямоугольника слоя в миллиметрах.</param>
/// <param name="MinYMm">Минимальная координата Y габаритного прямоугольника слоя в миллиметрах.</param>
/// <param name="MaxYMm">Максимальная координата Y габаритного прямоугольника слоя в миллиметрах.</param>
/// <param name="RowCount">Количество рядов (полос) на данном уровне.</param>
/// <param name="ElementCount">Количество позиционированных элементов на уровне, включенных в предпросмотр.</param>
/// <param name="Segments">Набор 2D-отрезков (полосы, маршрут, стрелки, маркеры), принадлежащих уровню.</param>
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
