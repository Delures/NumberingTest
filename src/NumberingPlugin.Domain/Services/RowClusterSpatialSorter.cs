using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Пространственная сортировка внутри одного уровня:
/// по рядам сверху вниз (Y по убыванию) с кластеризацией по допуску,
/// внутри ряда — слева направо (X по возрастанию).
/// Элементы без координат выносятся в конец уровня по ElementId.
/// </summary>
public sealed class RowClusterSpatialSorter : ISpatialSorter
{
    public IReadOnlyList<ElementSnapshot> SortWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm)
    {
        if (elements.Count <= 1)
        {
            return elements;
        }

        double tolerance = Math.Max(0.0, rowToleranceMm);
        var positioned = new List<ElementSnapshot>(elements.Count);
        var unpositioned = new List<ElementSnapshot>();

        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if (element.HasPosition)
            {
                positioned.Add(element);
            }
            else
            {
                unpositioned.Add(element);
            }
        }

        positioned.Sort(CompareTopToBottom);
        unpositioned.Sort((a, b) => a.Id.CompareTo(b.Id));

        var result = new List<ElementSnapshot>(elements.Count);
        if (positioned.Count > 0)
        {
            var currentRow = new List<ElementSnapshot> { positioned[0] };
            double rowAnchorY = positioned[0].Position!.Value.Y;

            for (int i = 1; i < positioned.Count; i++)
            {
                var item = positioned[i];
                double y = item.Position!.Value.Y;

                if (rowAnchorY - y <= tolerance)
                {
                    currentRow.Add(item);
                }
                else
                {
                    AppendSortedRow(currentRow, result);
                    currentRow.Clear();
                    currentRow.Add(item);
                    rowAnchorY = y;
                }
            }

            AppendSortedRow(currentRow, result);
        }

        result.AddRange(unpositioned);
        return result;
    }

    private static void AppendSortedRow(List<ElementSnapshot> row, List<ElementSnapshot> destination)
    {
        row.Sort(CompareLeftToRight);
        destination.AddRange(row);
    }

    private static int CompareTopToBottom(ElementSnapshot left, ElementSnapshot right)
    {
        var pLeft = left.Position!.Value;
        var pRight = right.Position!.Value;

        int cmp = pRight.Y.CompareTo(pLeft.Y);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = pLeft.X.CompareTo(pRight.X);
        if (cmp != 0)
        {
            return cmp;
        }

        return left.Id.CompareTo(right.Id);
    }

    private static int CompareLeftToRight(ElementSnapshot left, ElementSnapshot right)
    {
        var pLeft = left.Position!.Value;
        var pRight = right.Position!.Value;

        int cmp = pLeft.X.CompareTo(pRight.X);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = pRight.Y.CompareTo(pLeft.Y);
        if (cmp != 0)
        {
            return cmp;
        }

        return left.Id.CompareTo(right.Id);
    }
}
