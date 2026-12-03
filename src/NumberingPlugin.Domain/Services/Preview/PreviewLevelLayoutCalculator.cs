using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services.Preview;

/// <summary>
/// Вычисляет пространственную геометрию уровней для предпросмотра: группирует элементы по уровням,
/// кластеризует ряды и столбцы сетки, рассчитывает адаптивный масштаб и точный бюджет сегментов.
/// </summary>
internal sealed class PreviewLevelLayoutCalculator
{
    public const double MinBandPaddingMm = 300.0;
    public const double MaxBandPaddingMm = 2000.0;
    public const double SingleElementHalfWidthMm = 500.0;
    public const double MinPathSegmentLengthMm = 1.0;
    public const double MinArrowSegmentLengthMm = 250.0;
    public const int MaxBandDashes = 40;
    public const int MaxJumpDashes = 32;
    public const int MaxGridColumnsPerLevel = 40;

    private readonly ISpatialSorter _spatialSorter;

    /// <summary>Создает калькулятор геометрии на базе пространственного сортировщика нумерации.</summary>
    public PreviewLevelLayoutCalculator(ISpatialSorter spatialSorter)
    {
        _spatialSorter = spatialSorter;
    }

    /// <summary>Группирует позиционированные элементы по уровням и рассчитывает геометрию каждого слоя.</summary>
    public List<PreparedPreviewLevel> PrepareLevels(IReadOnlyList<PlannedElementNumber> items, double tolerance)
    {
        var levelBuckets = GroupPositionedByLevel(items);
        if (levelBuckets.Count == 0)
        {
            return new List<PreparedPreviewLevel>(0);
        }

        var preparedLevels = new List<PreparedPreviewLevel>(levelBuckets.Count);
        for (int i = 0; i < levelBuckets.Count; i++)
        {
            var bucket = levelBuckets[i];
            var clustering = _spatialSorter.ClusterWithinLevel(bucket.Elements, tolerance);
            if (clustering.Rows.Count == 0)
            {
                continue;
            }

            preparedLevels.Add(PrepareLevel(bucket, clustering, tolerance));
        }

        return preparedLevels;
    }

    /// <summary>Группирует позиционированные элементы плана по уровням с сохранением порядка уровней из <see cref="NumberingPlan"/>.</summary>
    private static List<LevelBucket> GroupPositionedByLevel(IReadOnlyList<PlannedElementNumber> items)
    {
        var map = new Dictionary<LevelKey, LevelBucket>();
        var ordered = new List<LevelBucket>();

        for (int i = 0; i < items.Count; i++)
        {
            var planned = items[i];
            var elem = planned.Element;
            if (!elem.HasPosition)
            {
                continue;
            }

            var key = new LevelKey(elem.HasLevel, elem.LevelId, elem.DisplayLevelName);
            if (!map.TryGetValue(key, out var bucket))
            {
                bucket = new LevelBucket(elem.LevelId, elem.DisplayLevelName, elem.LevelElevationMm);
                map[key] = bucket;
                ordered.Add(bucket);
            }

            bucket.Add(planned);
        }

        return ordered;
    }

    /// <summary>
    /// Вычисляет габариты слоя, адаптивный масштаб маркеров/стрелок, X-координаты столбцов сетки
    /// и точные счетчики сегментов для всех ступеней детализации.
    /// Полосы рядов опираются на <see cref="ElementSnapshot.Position"/> (точку сортировки),
    /// а маркеры, векторные номера, столбцы и стрелки маршрута — на <see cref="ElementSnapshot.EffectiveVisualCenter"/>.
    /// </summary>
    private static PreparedPreviewLevel PrepareLevel(
        LevelBucket bucket,
        SpatialLevelClustering clustering,
        double tolerance)
    {
        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        double minBandBottom = double.MaxValue;
        double maxBandTop = double.MinValue;
        double zSum = 0.0;

        var ordered = new List<PreviewOrderedElement>(bucket.Elements.Count);
        var xValues = new List<double>(bucket.Elements.Count);
        var bands = new PreviewBandGeometry[clustering.Rows.Count];

        for (int r = 0; r < clustering.Rows.Count; r++)
        {
            var row = clustering.Rows[r];
            double rowMinY = double.MaxValue;
            double rowMaxY = double.MinValue;

            for (int c = 0; c < row.Elements.Count; c++)
            {
                var elem = row.Elements[c];
                var sortPos = elem.Position!.Value;
                var visualPos = elem.EffectiveVisualCenter!.Value;

                if (sortPos.Y < rowMinY) rowMinY = sortPos.Y;
                if (sortPos.Y > rowMaxY) rowMaxY = sortPos.Y;

                if (sortPos.X < minX) minX = sortPos.X;
                if (sortPos.X > maxX) maxX = sortPos.X;
                if (sortPos.Y < minY) minY = sortPos.Y;
                if (sortPos.Y > maxY) maxY = sortPos.Y;

                if (visualPos.X < minX) minX = visualPos.X;
                if (visualPos.X > maxX) maxX = visualPos.X;
                if (visualPos.Y < minY) minY = visualPos.Y;
                if (visualPos.Y > maxY) maxY = visualPos.Y;

                zSum += visualPos.Z;
                xValues.Add(visualPos.X);

                var planned = bucket.PlannedById[elem.Id];
                ordered.Add(new PreviewOrderedElement(planned, row.RowIndex, visualPos));
            }

            double centerY = (rowMinY + rowMaxY) * 0.5;
            double topY;
            double bottomY;
            if (tolerance > 1e-3)
            {
                double half = tolerance * 0.5;
                topY = Math.Max(rowMaxY, centerY + half);
                if (r > 0 && topY > bands[r - 1].BottomYMm)
                {
                    topY = Math.Max(rowMaxY, bands[r - 1].BottomYMm);
                }

                bottomY = Math.Min(rowMinY, centerY - half);
            }
            else
            {
                topY = centerY;
                bottomY = centerY;
            }

            bands[r] = new PreviewBandGeometry(centerY, topY, bottomY);
            if (topY > maxBandTop) maxBandTop = topY;
            if (topY > maxY) maxY = topY;
            if (bottomY < minBandBottom) minBandBottom = bottomY;
            if (bottomY < minY) minY = bottomY;
        }

        double spanX = maxX - minX;
        double spanY = maxY - minY;
        var sizing = ComputeSizing(Math.Max(spanX, spanY));
        var bounds = ComputeLayerBounds(minX, maxX, minY, maxY, minBandBottom, maxBandTop, spanX, tolerance, sizing);
        double elevationMm = bucket.LevelElevationMm ?? (ordered.Count > 0 ? zSum / ordered.Count : 0.0);
        double[] columnXs = BuildGridColumnXs(xValues, tolerance);

        var budget = ComputeLevelBudget(
            clustering.Rows.Count,
            ordered,
            columnXs.Length,
            bounds.BandRightX - bounds.BandLeftX,
            tolerance);

        return new PreparedPreviewLevel(
            bucket.LevelId,
            bucket.LevelName,
            elevationMm,
            clustering.Rows.Count,
            bands,
            ordered,
            columnXs,
            bounds,
            sizing,
            budget);
    }

    /// <summary>Вычисляет адаптивные размеры маркеров и векторных цифр исходя из габарита уровня.</summary>
    private static PreviewSizing ComputeSizing(double levelSpan)
    {
        double markerRadius = PreviewGeometryPrimitives.Clamp(levelSpan * 0.014, 180.0, 380.0);
        double startOuterRadius = markerRadius * 1.65;
        double digitHeight = markerRadius * 1.35;
        double digitWidth = digitHeight * 0.58;
        double digitSpacing = digitWidth * 0.35;
        return new PreviewSizing(markerRadius, startOuterRadius, digitHeight, digitWidth, digitSpacing);
    }

    /// <summary>Вычисляет границы полос, рамки сетки и общие габариты слоя с учетом подписей и маркеров.</summary>
    private static PreviewLayerBounds ComputeLayerBounds(
        double minX,
        double maxX,
        double minY,
        double maxY,
        double minBandBottom,
        double maxBandTop,
        double spanX,
        double tolerance,
        PreviewSizing sizing)
    {
        double padX = spanX < 1e-3
            ? SingleElementHalfWidthMm
            : PreviewGeometryPrimitives.Clamp(spanX * 0.04, MinBandPaddingMm, MaxBandPaddingMm);
        double padY = tolerance > 1e-3
            ? Math.Min(300.0, Math.Max(100.0, tolerance * 0.5))
            : 200.0;

        double bandLeftX = minX - padX;
        double bandRightX = maxX + padX;
        double gridTopY = maxBandTop + padY;
        double gridBottomY = minBandBottom - padY;

        double maxLabelExtentX = sizing.MarkerRadiusMm * 1.15 + 5 * (sizing.DigitWidthMm + sizing.DigitSpacingMm);
        double maxLabelExtentY = sizing.MarkerRadiusMm * 0.55 + sizing.DigitHeightMm;
        double marginX = Math.Max(sizing.StartOuterRadiusMm, maxLabelExtentX);
        double marginY = Math.Max(sizing.StartOuterRadiusMm, maxLabelExtentY);

        return new PreviewLayerBounds(
            bandLeftX,
            bandRightX,
            gridTopY,
            gridBottomY,
            Math.Min(bandLeftX, minX - marginX),
            Math.Max(bandRightX, maxX + marginX),
            Math.Min(gridBottomY, minY - marginY),
            Math.Max(gridTopY, maxY + marginY));
    }

    /// <summary>Подсчитывает точное число сегментов каждого вида примитивов для уровня.</summary>
    private static PreviewSegmentBudget ComputeLevelBudget(
        int rowCount,
        List<PreviewOrderedElement> ordered,
        int columnCount,
        double bandWidth,
        double tolerance)
    {
        int solidSegmentsPerBand = tolerance > 1e-3 ? 5 : 1;
        int solidBandCount = rowCount * solidSegmentsPerBand;
        int columnSegmentCount = 2 + columnCount;

        int detailedBandSegmentCount;
        if (tolerance > 1e-3)
        {
            PreviewGeometryPrimitives.ComputeDashPattern(
                bandWidth,
                bandWidth / 28.0,
                250.0,
                900.0,
                MaxBandDashes,
                out double dashLen,
                out double step);
            int dashesPerBoundary = PreviewGeometryPrimitives.CountDashedSegments(bandWidth, dashLen, step, MaxBandDashes);
            detailedBandSegmentCount = rowCount * (1 + 2 * dashesPerBoundary + 2);
        }
        else
        {
            detailedBandSegmentCount = rowCount;
        }

        int solidPathCount = 0;
        int detailedPathCount = 0;
        int arrowCount = 0;
        for (int i = 1; i < ordered.Count; i++)
        {
            var prev = ordered[i - 1];
            var curr = ordered[i];
            double dx = curr.Position.X - prev.Position.X;
            double dy = curr.Position.Y - prev.Position.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < MinPathSegmentLengthMm)
            {
                continue;
            }

            solidPathCount++;
            if (prev.RowIndex == curr.RowIndex)
            {
                detailedPathCount++;
            }
            else
            {
                PreviewGeometryPrimitives.ComputeDashPattern(
                    len,
                    len / 24.0,
                    250.0,
                    800.0,
                    MaxJumpDashes,
                    out double dashLen,
                    out double step);
                detailedPathCount += PreviewGeometryPrimitives.CountDashedSegments(len, dashLen, step, MaxJumpDashes);
            }

            if (len >= MinArrowSegmentLengthMm)
            {
                arrowCount += 2;
            }
        }

        int diamondMarkerCount = ordered.Count * 6 + 4;
        int crossMarkerCount = ordered.Count * 2;

        int labelSegmentCount = 0;
        for (int i = 0; i < ordered.Count; i++)
        {
            labelSegmentCount += PreviewVectorFont.CountNumberLabelSegments(i + 1);
        }

        return new PreviewSegmentBudget(
            solidBandCount,
            detailedBandSegmentCount,
            columnSegmentCount,
            solidPathCount,
            detailedPathCount,
            arrowCount,
            diamondMarkerCount,
            crossMarkerCount,
            labelSegmentCount);
    }

    /// <summary>Выделяет уникальные X-столбцы сетки, объединяя близкие координаты X в пределах допуска кластера.</summary>
    private static double[] BuildGridColumnXs(List<double> xValues, double tolerance)
    {
        if (xValues.Count == 0)
        {
            return Array.Empty<double>();
        }

        xValues.Sort();
        double clusterTol = PreviewGeometryPrimitives.Clamp(tolerance * 0.4, 150.0, 400.0);
        var clusters = new List<double>();

        double sum = xValues[0];
        double anchor = xValues[0];
        int count = 1;

        for (int i = 1; i < xValues.Count; i++)
        {
            double x = xValues[i];
            if (x - anchor <= clusterTol)
            {
                sum += x;
                count++;
            }
            else
            {
                clusters.Add(sum / count);
                anchor = x;
                sum = x;
                count = 1;
            }
        }

        clusters.Add(sum / count);

        if (clusters.Count <= MaxGridColumnsPerLevel)
        {
            return clusters.ToArray();
        }

        var sampled = new double[MaxGridColumnsPerLevel];
        for (int i = 0; i < MaxGridColumnsPerLevel; i++)
        {
            int idx = (int)Math.Round((double)i * (clusters.Count - 1) / (MaxGridColumnsPerLevel - 1));
            sampled[i] = clusters[idx];
        }

        return sampled;
    }

    /// <summary>Ключ группировки элементов по уровню, совпадающий с правилом группировки в <see cref="NumberingPlanner"/>.</summary>
    private readonly record struct LevelKey(bool HasLevel, long? LevelId, string DisplayName);

    /// <summary>Временный контейнер позиционированных элементов одного уровня до запуска кластеризации.</summary>
    private sealed class LevelBucket
    {
        public long? LevelId { get; }
        public string LevelName { get; }
        public double? LevelElevationMm { get; }
        public List<ElementSnapshot> Elements { get; } = new();
        public Dictionary<long, PlannedElementNumber> PlannedById { get; } = new();

        public LevelBucket(long? levelId, string levelName, double? levelElevationMm)
        {
            LevelId = levelId;
            LevelName = levelName;
            LevelElevationMm = levelElevationMm;
        }

        public void Add(PlannedElementNumber planned)
        {
            Elements.Add(planned.Element);
            PlannedById[planned.Element.Id] = planned;
        }
    }
}
