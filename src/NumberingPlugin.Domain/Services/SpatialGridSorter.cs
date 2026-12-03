using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Пространственная сортировка элементов по регулярной сетке: сверху вниз по рядам, слева направо по столбцам.
/// Начало координат сетки — левый верхний угол bounding box позиционированных элементов уровня.
/// Детерминирована: внутри столбца элементы упорядочиваются по расстоянию от левого верхнего угла ячейки,
/// при равенстве расстояния — по Id. Элементы без координат — в конец уровня по Id.
/// </summary>
public sealed class SpatialGridSorter : ISpatialSorter
{
    /// <inheritdoc/>
    public IReadOnlyList<ElementSnapshot> SortWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double columnWidthMm,
        double rowHeightMm)
    {
        if (elements.Count <= 1)
        {
            return elements;
        }

        Split(elements, out var positioned, out var unpositioned);
        if (positioned.Count == 0)
        {
            return unpositioned;
        }

        SpatialGridLevel grid = BuildGrid(positioned, columnWidthMm, rowHeightMm);

        var result = new List<ElementSnapshot>(elements.Count);
        for (int r = 0; r < grid.Rows.Count; r++)
        {
            result.AddRange(grid.Rows[r].Elements);
        }

        result.AddRange(unpositioned);
        return result;
    }

    /// <inheritdoc/>
    public SpatialGridLevel ClusterWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double columnWidthMm,
        double rowHeightMm)
    {
        if (elements.Count == 0)
        {
            return new SpatialGridLevel(
                0, 0, 0, 0,
                Array.Empty<GridRowCluster>(),
                Array.Empty<double>(),
                Array.Empty<ElementSnapshot>());
        }

        Split(elements, out var positioned, out var unpositioned);
        if (positioned.Count == 0)
        {
            return new SpatialGridLevel(
                0, 0, 0, 0,
                Array.Empty<GridRowCluster>(),
                Array.Empty<double>(),
                unpositioned);
        }

        return BuildGrid(positioned, columnWidthMm, rowHeightMm, unpositioned);
    }

    /// <summary>Строит регулярную сетку из позиционированных элементов (непустые ряды сверху вниз).</summary>
    private static SpatialGridLevel BuildGrid(
        List<ElementSnapshot> positioned,
        double columnWidthMm,
        double rowHeightMm,
        IReadOnlyList<ElementSnapshot>? unpositioned = null)
    {
        double colW = Math.Max(1.0, columnWidthMm);
        double rowH = Math.Max(1.0, rowHeightMm);

        // Bounding box = начало координат сетки: minX слева, maxY сверху.
        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;

        for (int i = 0; i < positioned.Count; i++)
        {
            Point3D p = positioned[i].Position!.Value;
            if (p.X < minX) minX = p.X;
            if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.Y > maxY) maxY = p.Y;
        }

        var cells = new Dictionary<(int Row, int Col), List<ElementSnapshot>>();
        int maxCol = 0;

        for (int i = 0; i < positioned.Count; i++)
        {
            ElementSnapshot el = positioned[i];
            Point3D p = el.Position!.Value;
            int col = Math.Max(0, (int)Math.Floor((p.X - minX) / colW));
            int row = Math.Max(0, (int)Math.Floor((maxY - p.Y) / rowH));
            if (col > maxCol) maxCol = col;

            if (!cells.TryGetValue((row, col), out var list))
            {
                list = new List<ElementSnapshot>();
                cells[(row, col)] = list;
            }

            list.Add(el);
        }

        // Только непустые ряды, в порядке сверху вниз; внутри ряда — столбцы слева направо.
        var rowGroups = cells
            .GroupBy(kv => kv.Key.Row)
            .OrderBy(g => g.Key);

        var rows = new List<GridRowCluster>();
        foreach (var group in rowGroups)
        {
            int rowIndex = group.Key;
            double topY = maxY - rowIndex * rowH;
            double bottomY = topY - rowH;
            var rowElements = new List<ElementSnapshot>();

            foreach (var pair in group.OrderBy(kv => kv.Key.Col))
            {
                int col = pair.Key.Col;
                List<ElementSnapshot> cellItems = pair.Value;

                double originX = minX + col * colW;
                double originY = topY;
                cellItems.Sort((a, b) =>
                {
                    Point3D pa = a.Position!.Value;
                    Point3D pb = b.Position!.Value;
                    double da = DistSq(pa, originX, originY);
                    double db = DistSq(pb, originX, originY);
                    int cmp = da.CompareTo(db);
                    return cmp != 0 ? cmp : a.Id.CompareTo(b.Id);
                });

                rowElements.AddRange(cellItems);
            }

            rows.Add(new GridRowCluster(rowIndex, topY, bottomY, rowElements));
        }

        var columnXs = new List<double>(maxCol);
        for (int c = 1; c <= maxCol; c++)
        {
            columnXs.Add(minX + c * colW);
        }

        return new SpatialGridLevel(
            minX, maxX, minY, maxY,
            rows,
            columnXs,
            unpositioned ?? Array.Empty<ElementSnapshot>());
    }

    /// <summary>Квадрат расстояния от точки до левого верхнего угла ячейки (меньше — ближе).</summary>
    private static double DistSq(Point3D p, double originX, double originY)
    {
        double dx = p.X - originX;
        double dy = originY - p.Y;
        return dx * dx + dy * dy;
    }

    /// <summary>Разделяет элементы на позиционированные и без координат; последние — по Id.</summary>
    private static void Split(
        IReadOnlyList<ElementSnapshot> elements,
        out List<ElementSnapshot> positioned,
        out List<ElementSnapshot> unpositioned)
    {
        positioned = new List<ElementSnapshot>(elements.Count);
        unpositioned = new List<ElementSnapshot>();

        for (int i = 0; i < elements.Count; i++)
        {
            ElementSnapshot el = elements[i];
            if (el.HasPosition)
            {
                positioned.Add(el);
            }
            else
            {
                unpositioned.Add(el);
            }
        }

        unpositioned.Sort((a, b) => a.Id.CompareTo(b.Id));
    }
}
