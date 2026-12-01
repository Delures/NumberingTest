namespace NumberingPlugin.Revit.Categories;

/// <summary>
/// Способ извлечения позиции элемента (в мм) для пространственной сортировки.
/// Каждой стратегии в RevitElementLocationExtractor соответствует цепочка фолбэков.
/// </summary>
internal enum LocationExtractionStrategy
{
    /// <summary>Точка размещения (LocationPoint) — двери, окна, помещения.</summary>
    Point = 0,

    /// <summary>Середина кривой элемента (LocationCurve).</summary>
    CurveMidpoint = 1,

    /// <summary>Центр габаритного бокса — универсальный фолбэк.</summary>
    BoundingBoxCenter = 2,

    /// <summary>Точка кривой, выбранная доменным SpatialPointSelector.SelectTopLeft, — стены.</summary>
    CurveTopLeft = 3
}