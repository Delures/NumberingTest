using Autodesk.Revit.DB;

namespace NumberingPlugin.Revit.Categories;

internal sealed record RevitCategoryDefinition(
    string Key,
    string DisplayName,
    BuiltInCategory BuiltInCategory,
    BuiltInParameter TargetParameter,
    string TargetParameterDisplayName,
    string DefaultTemplate,
    LocationExtractionStrategy LocationStrategy,
    Func<Element, bool>? ElementFilter = null);
