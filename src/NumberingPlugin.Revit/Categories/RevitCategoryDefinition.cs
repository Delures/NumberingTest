using Autodesk.Revit.DB;

namespace NumberingPlugin.Revit.Categories;

internal enum LocationExtractionStrategy
{
    Point = 0,
    CurveMidpoint = 1,
    BoundingBoxCenter = 2
}

internal sealed record RevitCategoryDefinition(
    string Key,
    string DisplayName,
    BuiltInCategory BuiltInCategory,
    BuiltInParameter TargetParameter,
    string TargetParameterDisplayName,
    string DefaultTemplate,
    LocationExtractionStrategy LocationStrategy);
