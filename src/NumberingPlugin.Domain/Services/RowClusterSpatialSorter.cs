using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Пространственная сортировка внутри одного уровня:
/// гибридная кластеризация по рядам сверху вниз (Y по убыванию) по разрыву между соседними
/// элементами и ограничителю общей высоты ряда, внутри ряда — слева направо (X по возрастанию).
/// Элементы без координат выносятся в конец уровня по ElementId.
/// </summary>
public sealed class RowClusterSpatialSorter : ISpatialSorter
{
    /// <summary>
    /// Множитель максимальной высоты одного ряда (<c>rowToleranceMm * MaxRowSpanFactor</c>),
    /// ограничивающий «эффект цепочки» на наклонных стенах и ступенчатых раскладках.
    /// </summary>
    public const double MaxRowSpanFactor = 2.0;

    /// <summary>
    /// Кластеризует элементы на полосы рядов и упорядочивает их.
    /// </summary>
    /// <remarks>
    /// Алгоритм: элементы с координатами сортируются по убыванию Y (сверху вниз), затем одним проходом
    /// собираются в полосы. Очередной элемент добавляется в текущую полосу, пока разрыв от предыдущего
    /// элемента по Y не превышает <paramref name="rowToleranceMm"/> и общая высота полосы от её верхнего
    /// якоря не превышает <c>rowToleranceMm * MaxRowSpanFactor</c>. Иначе полоса финализируется
    /// (сортировка по возрастанию X, слева направо) и начинается новая.
    /// Все сравнения при равенстве координат завершаются сравнением Id — порядок детерминирован.
    /// Элементы без координат выносятся в конец по возрастанию Id. Отрицательный допуск приводится к 0.
    /// </remarks>
    /// <param name="elements">Элементы одного уровня.</param>
    /// <param name="rowToleranceMm">Допустимый разрыв по Y между соседними элементами ряда, мм.</param>
    /// <returns>Новый отсортированный список.</returns>
    public IReadOnlyList<ElementSnapshot> SortWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm)
    {
        if (elements.Count <= 1)
        {
            return elements;
        }

        double tolerance = Math.Max(0.0, rowToleranceMm);
        double maxRowSpan = tolerance * MaxRowSpanFactor;
        SplitAndSort(elements, out var positioned, out var unpositioned);

        var result = new List<ElementSnapshot>(elements.Count);
        if (positioned.Count > 0)
        {
            var currentRow = new List<ElementSnapshot> { positioned[0] };
            double rowAnchorY = positioned[0].Position!.Value.Y;
            double previousY = rowAnchorY;

            for (int i = 1; i < positioned.Count; i++)
            {
                var item = positioned[i];
                double y = item.Position!.Value.Y;

                if (BelongsToCurrentRow(rowAnchorY, previousY, y, tolerance, maxRowSpan))
                {
                    currentRow.Add(item);
                    previousY = y;
                }
                else
                {
                    AppendSortedRow(currentRow, result);
                    currentRow.Clear();
                    currentRow.Add(item);
                    rowAnchorY = y;
                    previousY = y;
                }
            }

            AppendSortedRow(currentRow, result);
        }

        result.AddRange(unpositioned);
        return result;
    }

    /// <summary>
    /// Кластеризует элементы уровня в полосы рядов и возвращает их вместе с границами полос
    /// (<see cref="SpatialRowCluster.AnchorYMm"/> и <see cref="SpatialRowCluster.BandBottomYMm"/>).
    /// </summary>
    /// <param name="elements">Элементы одного уровня.</param>
    /// <param name="rowToleranceMm">Допустимый разрыв по Y между соседними элементами ряда, мм (отрицательный приводится к 0).</param>
    /// <returns>Кластеризация уровня: список рядов сверху вниз и список элементов без координат.</returns>
    public SpatialLevelClustering ClusterWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm)
    {
        if (elements.Count == 0)
        {
            return new SpatialLevelClustering(
                Array.Empty<SpatialRowCluster>(),
                Array.Empty<ElementSnapshot>());
        }

        double tolerance = Math.Max(0.0, rowToleranceMm);
        double maxRowSpan = tolerance * MaxRowSpanFactor;
        SplitAndSort(elements, out var positioned, out var unpositioned);

        if (positioned.Count == 0)
        {
            return new SpatialLevelClustering(
                Array.Empty<SpatialRowCluster>(),
                unpositioned);
        }

        var rows = new List<SpatialRowCluster>();
        var currentRow = new List<ElementSnapshot> { positioned[0] };
        double rowAnchorY = positioned[0].Position!.Value.Y;
        double previousY = rowAnchorY;
        int rowIndex = 0;

        for (int i = 1; i < positioned.Count; i++)
        {
            var item = positioned[i];
            double y = item.Position!.Value.Y;

            if (BelongsToCurrentRow(rowAnchorY, previousY, y, tolerance, maxRowSpan))
            {
                currentRow.Add(item);
                previousY = y;
            }
            else
            {
                currentRow.Sort(CompareLeftToRight);
                rows.Add(new SpatialRowCluster(
                    rowIndex++,
                    rowAnchorY,
                    ComputeBandBottom(rowAnchorY, previousY, tolerance, maxRowSpan),
                    currentRow.ToArray()));

                currentRow.Clear();
                currentRow.Add(item);
                rowAnchorY = y;
                previousY = y;
            }
        }

        currentRow.Sort(CompareLeftToRight);
        rows.Add(new SpatialRowCluster(
            rowIndex,
            rowAnchorY,
            ComputeBandBottom(rowAnchorY, previousY, tolerance, maxRowSpan),
            currentRow.ToArray()));

        return new SpatialLevelClustering(rows, unpositioned);
    }

    /// <summary>
    /// Проверяет, относится ли следующий по убыванию Y элемент к текущему ряду:
    /// шаг от предыдущего элемента не превышает допуск разрыва, а общий размах от верхнего якоря — предел высоты ряда.
    /// </summary>
    private static bool BelongsToCurrentRow(
        double rowAnchorY,
        double previousY,
        double currentY,
        double gapTolerance,
        double maxRowSpan) =>
        previousY - currentY <= gapTolerance && rowAnchorY - currentY <= maxRowSpan;

    /// <summary>
    /// Вычисляет нижнюю границу отсечения ряда, ниже которой следующий элемент открывает новый ряд.
    /// </summary>
    private static double ComputeBandBottom(
        double rowAnchorY,
        double lastElementY,
        double gapTolerance,
        double maxRowSpan) =>
        Math.Max(lastElementY - gapTolerance, rowAnchorY - maxRowSpan);

    /// <summary>
    /// Разделяет элементы на позиционированные и без координат, предварительно сортируя
    /// первые сверху вниз, а вторые — по возрастанию Id.
    /// </summary>
    private static void SplitAndSort(
        IReadOnlyList<ElementSnapshot> elements,
        out List<ElementSnapshot> positioned,
        out List<ElementSnapshot> unpositioned)
    {
        positioned = new List<ElementSnapshot>(elements.Count);
        unpositioned = new List<ElementSnapshot>();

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
    }

    /// <summary>Финализирует полосу: сортирует слева направо и переносит в результат.</summary>
    private static void AppendSortedRow(List<ElementSnapshot> row, List<ElementSnapshot> destination)
    {
        row.Sort(CompareLeftToRight);
        destination.AddRange(row);
    }

    /// <summary>Сравнение «сверху вниз»: Y по убыванию, при равенстве — X по возрастанию, затем Id (детерминизм).</summary>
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

    /// <summary>Сравнение «слева направо» внутри полосы: X по возрастанию, при равенстве — Y по убыванию, затем Id.</summary>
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
