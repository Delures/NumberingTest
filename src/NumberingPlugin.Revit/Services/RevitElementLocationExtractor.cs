using Autodesk.Revit.DB;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Revit.Categories;

namespace NumberingPlugin.Revit.Services;

internal static class RevitElementLocationExtractor
{
    private const double FeetToMillimeters = 304.8;

    public static Point3D? TryGetPositionMm(Element element, LocationExtractionStrategy strategy)
    {
        // Неразмещенные (или нелокализованные) помещения не имеют Location.
        if (element.Location is null && element.Category?.Id.IntegerValueOrValueEquals(BuiltInCategory.OST_Rooms) == true)
        {
            return null;
        }

        if (strategy == LocationExtractionStrategy.CurveTopLeft)
        {
            Point3D? topLeft = TryGetCurveTopLeftMm(element);
            if (topLeft.HasValue)
            {
                return topLeft;
            }
        }

        XYZ? xyz = strategy switch
        {
            LocationExtractionStrategy.CurveTopLeft => TryGetLocationPoint(element)
                                                       ?? TryGetBoundingBoxCenter(element),
            LocationExtractionStrategy.CurveMidpoint => TryGetCurveMidpoint(element)
                                                        ?? TryGetLocationPoint(element)
                                                        ?? TryGetBoundingBoxCenter(element),
            LocationExtractionStrategy.Point => TryGetLocationPoint(element)
                                                ?? TryGetCurveMidpoint(element)
                                                ?? TryGetBoundingBoxCenter(element),
            _ => TryGetBoundingBoxCenter(element)
                 ?? TryGetLocationPoint(element)
                 ?? TryGetCurveMidpoint(element)
        };

        if (xyz is null || !IsValidXyz(xyz))
        {
            return null;
        }

        return ToPoint3DMm(xyz);
    }

    private static Point3D? TryGetCurveTopLeftMm(Element element)
    {
        if (element.Location is not LocationCurve lc || lc.Curve is null)
        {
            return null;
        }

        Curve curve = lc.Curve;
        if (!curve.IsBound)
        {
            XYZ start = curve.GetEndPoint(0);
            return IsValidXyz(start) ? ToPoint3DMm(start) : null;
        }

        if (curve is Line)
        {
            var endpoints = new List<Point3D>(2);
            XYZ p0 = curve.GetEndPoint(0);
            XYZ p1 = curve.GetEndPoint(1);
            if (IsValidXyz(p0))
            {
                endpoints.Add(ToPoint3DMm(p0));
            }
            if (IsValidXyz(p1))
            {
                endpoints.Add(ToPoint3DMm(p1));
            }
            return SpatialPointSelector.SelectTopLeft(endpoints);
        }

        IList<XYZ> tessellated = curve.Tessellate();
        var points = new List<Point3D>(tessellated.Count);
        for (int i = 0; i < tessellated.Count; i++)
        {
            if (IsValidXyz(tessellated[i]))
            {
                points.Add(ToPoint3DMm(tessellated[i]));
            }
        }

        return SpatialPointSelector.SelectTopLeft(points);
    }

    private static Point3D ToPoint3DMm(XYZ xyz) =>
        new(xyz.X * FeetToMillimeters, xyz.Y * FeetToMillimeters, xyz.Z * FeetToMillimeters);

    private static XYZ? TryGetLocationPoint(Element element)
    {
        return element.Location is LocationPoint lp ? lp.Point : null;
    }

    private static XYZ? TryGetCurveMidpoint(Element element)
    {
        if (element.Location is not LocationCurve lc || lc.Curve is null)
        {
            return null;
        }

        return lc.Curve.IsBound
            ? lc.Curve.Evaluate(0.5, true)
            : lc.Curve.GetEndPoint(0);
    }

    private static XYZ? TryGetBoundingBoxCenter(Element element)
    {
        BoundingBoxXYZ? bb = element.get_BoundingBox(null);
        if (bb is null)
        {
            return null;
        }

        return (bb.Min + bb.Max) * 0.5;
    }

    private static bool IsValidXyz(XYZ point)
    {
        return !double.IsNaN(point.X) && !double.IsInfinity(point.X)
            && !double.IsNaN(point.Y) && !double.IsInfinity(point.Y)
            && !double.IsNaN(point.Z) && !double.IsInfinity(point.Z);
    }

    private static bool IntegerValueOrValueEquals(this ElementId id, BuiltInCategory category)
    {
#if REVIT2024_OR_GREATER
        return id.Value == (long)category;
#else
        return id.IntegerValue == (int)category;
#endif
    }
}
