using Autodesk.Revit.DB;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Revit.Compatibility;

namespace NumberingPlugin.Revit.Services.Preview;

/// <summary>
/// Сопоставляет сцену предпросмотра с конкретным видом Revit: фильтрует применимые слои уровней,
/// вычисляет рабочую отметку Z в <c>PlanViewRange</c> и 3D-габариты <see cref="Outline"/>.
/// </summary>
internal static class RevitPreviewViewResolver
{
    public const double MmToFeet = 1.0 / 304.8;
    public const double ThreeDZOffsetFeet = 150.0 * MmToFeet;

    /// <summary>
    /// Отбирает слои сцены, применимые к данному виду: для <see cref="ViewPlan"/> — только слой уровня
    /// <c>GenLevel</c> (с расчетом Z внутри <c>ViewRange</c>), для <see cref="View3D"/> — все непустые слои.
    /// </summary>
    public static bool TryResolveApplicableLayers(
        View dBView,
        PreviewSceneSnapshot state,
        out List<LevelPreviewLayer> applicableLayers,
        out double planRenderZ)
    {
        applicableLayers = new List<LevelPreviewLayer>();
        planRenderZ = 0.0;

        if (state.Scene.IsEmpty || string.IsNullOrEmpty(state.DocumentKey))
        {
            return false;
        }

        if (!IsSupportedViewType(dBView.ViewType))
        {
            return false;
        }

        Document? doc = dBView.Document;
        if (doc is null || !doc.IsValidObject || !string.Equals(doc.GetDocumentKey(), state.DocumentKey, StringComparison.Ordinal))
        {
            return false;
        }

        if (dBView is ViewPlan viewPlan)
        {
            Level? genLevel = viewPlan.GenLevel;
            if (genLevel is null)
            {
                return false;
            }

            long levelId = genLevel.Id.GetIdValue();
            for (int i = 0; i < state.Scene.Layers.Count; i++)
            {
                var layer = state.Scene.Layers[i];
                if (layer.LevelId == levelId && layer.Segments.Count > 0)
                {
                    applicableLayers.Add(layer);
                }
            }

            if (applicableLayers.Count == 0)
            {
                return false;
            }

            planRenderZ = ComputePlanRenderZFeet(viewPlan, applicableLayers[0].ElevationMm * MmToFeet);
            return true;
        }

        if (dBView is View3D)
        {
            for (int i = 0; i < state.Scene.Layers.Count; i++)
            {
                var layer = state.Scene.Layers[i];
                if (layer.Segments.Count > 0)
                {
                    applicableLayers.Add(layer);
                }
            }

            return applicableLayers.Count > 0;
        }

        return false;
    }

    /// <summary>Вычисляет 3D-габариты (<see cref="Outline"/> в футах) всех применимых слоев на данном виде.</summary>
    public static Outline ComputeBoundingBox(
        View dBView,
        IReadOnlyList<LevelPreviewLayer> layers,
        double planRenderZ)
    {
        bool isPlan = dBView is ViewPlan;
        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        double minZ = double.MaxValue;
        double maxZ = double.MinValue;

        for (int i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            double x0 = layer.MinXMm * MmToFeet;
            double x1 = layer.MaxXMm * MmToFeet;
            double y0 = layer.MinYMm * MmToFeet;
            double y1 = layer.MaxYMm * MmToFeet;
            double z = isPlan ? planRenderZ : layer.ElevationMm * MmToFeet + ThreeDZOffsetFeet;

            if (x0 < minX) minX = x0;
            if (x1 > maxX) maxX = x1;
            if (y0 < minY) minY = y0;
            if (y1 > maxY) maxY = y1;
            if (z < minZ) minZ = z;
            if (z > maxZ) maxZ = z;
        }

        if (minX > maxX)
        {
            return new Outline(XYZ.Zero, XYZ.Zero);
        }

        return new Outline(
            new XYZ(minX - 0.5, minY - 0.5, minZ - 0.5),
            new XYZ(maxX + 0.5, maxY + 0.5, maxZ + 0.5));
    }

    /// <summary>Фильтрует поддерживаемые типы видов: планы (этажей, потолков, зон, конструктивные) и 3D-виды.</summary>
    private static bool IsSupportedViewType(ViewType viewType) =>
        viewType is ViewType.FloorPlan
            or ViewType.CeilingPlan
            or ViewType.AreaPlan
            or ViewType.EngineeringPlan
            or ViewType.ThreeD;

    /// <summary>
    /// Вычисляет Z-координату отрисовки на плане в футах внутри видимого диапазона <see cref="PlanViewRange"/>:
    /// для обычных планов — строго выше <c>CutPlane</c> (в сторону <c>TopClipPlane</c>), чтобы линии, маркеры
    /// и стрелки не перекрывались заливкой рассечённых стен; для планов потолков — чуть ниже <c>CutPlane</c>.
    /// </summary>
    private static double ComputePlanRenderZFeet(ViewPlan viewPlan, double fallbackLevelElevationFt)
    {
        double baseElevation = viewPlan.GenLevel?.Elevation ?? fallbackLevelElevationFt;
        using PlanViewRange? viewRange = viewPlan.GetViewRange();
        if (viewRange is null || !viewRange.IsValidObject)
        {
            return baseElevation + 1500.0 * MmToFeet;
        }

        Document doc = viewPlan.Document;
        bool hasCut = TryResolvePlaneZFeet(doc, viewPlan, viewRange, PlanViewPlane.CutPlane, out double cutZ);
        bool hasBottom = TryResolvePlaneZFeet(doc, viewPlan, viewRange, PlanViewPlane.BottomClipPlane, out double bottomZ);
        bool hasTop = TryResolvePlaneZFeet(doc, viewPlan, viewRange, PlanViewPlane.TopClipPlane, out double topZ);

        if (viewPlan.ViewType == ViewType.CeilingPlan)
        {
            if (hasCut && hasBottom && cutZ > bottomZ + 0.02)
            {
                return cutZ - Math.Min(0.5, (cutZ - bottomZ) * 0.35);
            }

            if (hasCut)
            {
                return cutZ - 0.08;
            }

            if (hasBottom)
            {
                return bottomZ + 0.15;
            }

            return baseElevation + 300.0 * MmToFeet;
        }

        if (hasCut && hasTop && topZ > cutZ + 0.02)
        {
            return cutZ + Math.Min(0.5, (topZ - cutZ) * 0.35);
        }

        if (hasCut)
        {
            return cutZ + 0.08;
        }

        if (hasTop)
        {
            return topZ - 0.15;
        }

        return baseElevation + 1500.0 * MmToFeet;
    }

    /// <summary>Разрешает абсолютную отметку заданной плоскости <see cref="PlanViewPlane"/> в футах (с учетом <c>Current</c> и явного уровня).</summary>
    private static bool TryResolvePlaneZFeet(
        Document doc,
        ViewPlan viewPlan,
        PlanViewRange viewRange,
        PlanViewPlane plane,
        out double zFeet)
    {
        ElementId levelId = viewRange.GetLevelId(plane);
        if (levelId == ElementId.InvalidElementId
            || levelId == PlanViewRange.Unlimited
            || levelId == PlanViewRange.LevelAbove
            || levelId == PlanViewRange.LevelBelow)
        {
            zFeet = 0.0;
            return false;
        }

        Level? level = levelId == PlanViewRange.Current
            ? viewPlan.GenLevel
            : doc.GetElement(levelId) as Level;

        if (level is null)
        {
            zFeet = 0.0;
            return false;
        }

        zFeet = level.Elevation + viewRange.GetOffset(plane);
        return true;
    }
}
