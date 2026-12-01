namespace NumberingPlugin.Revit.Categories;

internal enum LocationExtractionStrategy
{
    Point = 0,
    CurveMidpoint = 1,
    BoundingBoxCenter = 2,
    CurveTopLeft = 3
}