using Autodesk.Revit.DB;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using NumberingPlugin.Revit.Categories;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Извлекает позицию элемента в миллиметрах для пространственной сортировки.
/// Стратегия задается определением категории; каждая стратегия имеет цепочку фолбэков.
/// Неразмещенные элементы возвращают null — сортировщик уносит их в конец списка.
/// </summary>
internal static class RevitElementLocationExtractor
{
    /// <summary>
    /// Позиция элемента в мм по стратегии категории:
    /// CurveTopLeft — «верхняя левая» точка кривой (линии) через доменный SpatialPointSelector.SelectTopLeft;
    /// CurveMidpoint — середина кривой; Point — точка размещения (LocationPoint).
    /// Фолбэки при недоступном основном источнике: точка размещения → середина кривой → центр габаритного бокса.
    /// Помещения без Location (неразмещенные) дают null.
    /// </summary>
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

    /// <summary>
    /// Возвращает визуальный центр элемента в миллиметрах для отрисовки маркеров и стрелок маршрута во вьюпорте:
    /// для стен (<see cref="LocationExtractionStrategy.CurveTopLeft"/>) — середину кривой (чтобы маркеры
    /// и стрелки не накладывались в общих углах), для остальных стратегий — исходную точку <paramref name="sortPosition"/>.
    /// </summary>
    public static Point3D? TryGetVisualCenterMm(
        Element element,
        LocationExtractionStrategy strategy,
        Point3D? sortPosition)
    {
        if (strategy != LocationExtractionStrategy.CurveTopLeft)
        {
            return sortPosition;
        }

        XYZ? xyz = TryGetCurveMidpoint(element)
                   ?? TryGetBoundingBoxCenter(element);

        if (xyz is null || !IsValidXyz(xyz))
        {
            return sortPosition;
        }

        return ToPoint3DMm(xyz);
    }

    /// <summary>
    /// «Верхняя левая» точка кривой элемента: у Line выбирается из двух концов, у остальных кривых —
    /// из всех точек тесселяции; выбор делает доменный SpatialPointSelector.SelectTopLeft.
    /// Незамкнутая/несвязанная кривая (!IsBound) — стартовая точка.
    /// </summary>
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

    /// <summary>Переводит XYZ (внутренние единицы Revit) в доменный Point3D (миллиметры).</summary>
    private static Point3D ToPoint3DMm(XYZ xyz) =>
        new(
            UnitUtils.ConvertFromInternalUnits(xyz.X, UnitTypeId.Millimeters),
            UnitUtils.ConvertFromInternalUnits(xyz.Y, UnitTypeId.Millimeters),
            UnitUtils.ConvertFromInternalUnits(xyz.Z, UnitTypeId.Millimeters));

    /// <summary>Точка размещения элемента (LocationPoint.Point) или null, если размещение не точечное.</summary>
    private static XYZ? TryGetLocationPoint(Element element)
    {
        return element.Location is LocationPoint lp ? lp.Point : null;
    }

    /// <summary>Середина связанной кривой (Evaluate(0.5)), для несвязанной — стартовая точка; null при отсутствии LocationCurve.</summary>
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

    /// <summary>Центр габаритного бокса элемента в глобальных координатах (view = null); последний фолбэк.</summary>
    private static XYZ? TryGetBoundingBoxCenter(Element element)
    {
        BoundingBoxXYZ? bb = element.get_BoundingBox(null);
        if (bb is null)
        {
            return null;
        }

        return (bb.Min + bb.Max) * 0.5;
    }

    /// <summary>Отсекает NaN/Infinity в координатах — Revit возвращает их для некоторых неразмещенных элементов.</summary>
    private static bool IsValidXyz(XYZ point)
    {
        return !double.IsNaN(point.X) && !double.IsInfinity(point.X)
            && !double.IsNaN(point.Y) && !double.IsInfinity(point.Y)
            && !double.IsNaN(point.Z) && !double.IsInfinity(point.Z);
    }

    /// <summary>
    /// Совместимость версий: в Revit 2024+ ElementId хранит long (<c>Value</c>),
    /// в более ранних — int (<c>IntegerValue</c>); сравнение с BuiltInCategory через условную компиляцию.
    /// </summary>
    private static bool IntegerValueOrValueEquals(this ElementId id, BuiltInCategory category)
    {
#if REVIT2024_OR_GREATER
        return id.Value == (long)category;
#else
        return id.IntegerValue == (int)category;
#endif
    }
}
