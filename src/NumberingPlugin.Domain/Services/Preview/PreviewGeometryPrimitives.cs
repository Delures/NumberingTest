using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services.Preview;

/// <summary>
/// Базовые геометрические примитивы 2D-сцены предпросмотра: ограничение диапазона,
/// разбиение отрезков на пунктирные штрихи и построение ромбовидных маркеров.
/// </summary>
internal static class PreviewGeometryPrimitives
{
    /// <summary>Локальный Clamp для совместимости с .NET Framework 4.8 (где нет Math.Clamp).</summary>
    public static double Clamp(double value, double min, double max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    /// <summary>Рассчитывает длину штриха и шаг пунктира, равномерно покрывающего длину <paramref name="totalLength"/>.</summary>
    public static void ComputeDashPattern(
        double totalLength,
        double preferredDash,
        double minDash,
        double maxDash,
        int maxDashes,
        out double dashLen,
        out double step)
    {
        if (totalLength <= 1e-3)
        {
            dashLen = 0.0;
            step = 1.0;
            return;
        }

        dashLen = Clamp(preferredDash, minDash, maxDash);
        step = dashLen * 1.6;
        if (totalLength / step > maxDashes)
        {
            step = totalLength / maxDashes;
            dashLen = step * 0.625;
        }
    }

    /// <summary>Точный подсчет количества штрихов пунктира (идентичный циклу <see cref="EmitDashedLine"/>).</summary>
    public static int CountDashedSegments(double totalLength, double dashLen, double step, int maxDashes)
    {
        if (totalLength <= 1e-3 || dashLen <= 1e-3 || step <= 1e-3)
        {
            return 0;
        }

        int count = 0;
        for (double pos = 0.0; pos < totalLength - 1e-3 && count < maxDashes; pos += step)
        {
            double end = Math.Min(pos + dashLen, totalLength);
            if (end - pos > 1e-3)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>Разбивает отрезок на пунктирные штрихи заданного типа с точным соблюдением лимита <paramref name="maxDashes"/>.</summary>
    public static void EmitDashedLine(
        double x1,
        double y1,
        double x2,
        double y2,
        double dashLen,
        double step,
        int maxDashes,
        PreviewLineKind kind,
        List<PreviewSegment2D> segments)
    {
        double dx = x2 - x1;
        double dy = y2 - y1;
        double totalLength = Math.Sqrt(dx * dx + dy * dy);
        if (totalLength <= 1e-3 || dashLen <= 1e-3 || step <= 1e-3)
        {
            return;
        }

        double ux = dx / totalLength;
        double uy = dy / totalLength;
        int count = 0;

        for (double pos = 0.0; pos < totalLength - 1e-3 && count < maxDashes; pos += step)
        {
            double end = Math.Min(pos + dashLen, totalLength);
            if (end - pos <= 1e-3)
            {
                continue;
            }

            segments.Add(new PreviewSegment2D(
                x1 + ux * pos,
                y1 + uy * pos,
                x1 + ux * end,
                y1 + uy * end,
                kind));
            count++;
        }
    }

    /// <summary>Добавляет 4 ребра ромба с центром (<paramref name="cx"/>, <paramref name="cy"/>) и полудиагональю <paramref name="r"/>.</summary>
    public static void AddDiamond(
        List<PreviewSegment2D> segments,
        double cx,
        double cy,
        double r,
        PreviewLineKind kind)
    {
        segments.Add(new PreviewSegment2D(cx, cy + r, cx + r, cy, kind));
        segments.Add(new PreviewSegment2D(cx + r, cy, cx, cy - r, kind));
        segments.Add(new PreviewSegment2D(cx, cy - r, cx - r, cy, kind));
        segments.Add(new PreviewSegment2D(cx - r, cy, cx, cy + r, kind));
    }
}
