using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Выбор опорной точки для линейных и криволинейных элементов.
/// </summary>
public static class SpatialPointSelector
{
    /// <summary>
    /// Возвращает самую верхнюю точку (с максимальным Y); при разнице по Y в пределах допуска
    /// (например, у горизонтальных или почти горизонтальных стен) выбирается самая левая (с минимальным X).
    /// </summary>
    public static Point3D? SelectTopLeft(IReadOnlyList<Point3D> points, double yEpsilonMm = 1.0)
    {
        if (points.Count == 0)
        {
            return null;
        }

        double eps = Math.Max(0.0, yEpsilonMm);
        double maxY = points[0].Y;
        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].Y > maxY)
            {
                maxY = points[i].Y;
            }
        }

        Point3D best = points[0];
        bool hasBest = false;

        for (int i = 0; i < points.Count; i++)
        {
            Point3D candidate = points[i];
            if (maxY - candidate.Y > eps)
            {
                continue;
            }

            if (!hasBest
                || candidate.X < best.X
                || (candidate.X.Equals(best.X) && candidate.Y > best.Y))
            {
                best = candidate;
                hasBest = true;
            }
        }

        return best;
    }
}
