using System.Globalization;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Строит детерминированную сцену предпросмотра полос рядов, вертикальной сетки столбцов,
/// маршрута нумерации, маркеров и векторных номеров элементов с прогрессивным упрощением под заданный бюджет.
/// </summary>
/// <remarks>
/// Чтобы предпросмотр оставался отзывчивым на больших моделях и гарантированно помещался в 16-битный
/// <c>IndexBuffer</c> DirectContext3D, при превышении бюджета <c>maxTotalSegments</c> последовательно
/// отключаются тяжелые детали в 6 ступеней:
/// 1) FullWithLabels — пунктирные полосы рядов, вертикальные столбцы и рамка сетки, маршрут с пунктирными переносами и стрелками, ромбы с перекрестием и векторные номера 1, 2, 3...;
/// 2) FullNoLabels — то же без векторных номеров;
/// 3) CompactMarkers — сплошные полосы, сплошной маршрут без стрелок и кресты вместо ромбов;
/// 4) BandsAndPath — сплошные полосы и сплошной маршрут без маркеров;
/// 5) BandsOnly — только сплошные полосы рядов;
/// 6) TruncatedBands — только верхние линии полос до исчерпания бюджета.
/// </remarks>
public sealed class ViewportPreviewBuilder : IViewportPreviewBuilder
{
    /// <summary>Бюджет сегментов по умолчанию (до 24 000 вершин — с большим запасом под 65 535 лимит 16-битного буфера).</summary>
    public const int DefaultMaxTotalSegments = 12_000;

    private const double MinBandPaddingMm = 300.0;
    private const double MaxBandPaddingMm = 2000.0;
    private const double SingleElementHalfWidthMm = 500.0;
    private const double MinPathSegmentLengthMm = 1.0;
    private const double MinArrowSegmentLengthMm = 250.0;
    private const int MaxBandDashes = 40;
    private const int MaxJumpDashes = 32;
    private const int MaxGridColumnsPerLevel = 40;

    private readonly ISpatialSorter _spatialSorter;

    /// <summary>Создает построитель, использующий тот же <see cref="ISpatialSorter"/>, что и планировщик нумерации.</summary>
    public ViewportPreviewBuilder(ISpatialSorter spatialSorter)
    {
        _spatialSorter = spatialSorter;
    }

    /// <summary>
    /// Строит 2D-сцену предпросмотра по уровням с автоматическим подбором уровня детализации под <paramref name="maxTotalSegments"/>.
    /// </summary>
    /// <param name="plan">План нумерации (учитываются только элементы с координатами).</param>
    /// <param name="rowToleranceMm">Высота полосы ряда в миллиметрах.</param>
    /// <param name="maxTotalSegments">Верхний предел числа отрезков в итоговой сцене (минимум 1).</param>
    /// <returns>Готовая сцена предпросмотра или <see cref="ViewportPreviewScene.Empty"/>.</returns>
    public ViewportPreviewScene Build(
        NumberingPlan plan,
        double rowToleranceMm,
        int maxTotalSegments = DefaultMaxTotalSegments)
    {
        if (plan.Items.Count == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        int budget = Math.Max(1, maxTotalSegments);
        double tolerance = Math.Max(0.0, rowToleranceMm);

        var levelBuckets = GroupPositionedByLevel(plan.Items);
        if (levelBuckets.Count == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        int solidSegmentsPerBand = tolerance > 1e-3 ? 5 : 1;
        var preparedLevels = new List<PreparedLevelData>(levelBuckets.Count);

        int totalSolidBandSegments = 0;
        int totalDetailedBandSegments = 0;
        int totalColumnSegments = 0;
        int totalSolidPathSegments = 0;
        int totalDetailedPathSegments = 0;
        int totalArrowSegments = 0;
        int totalDiamondMarkerSegments = 0;
        int totalCrossMarkerSegments = 0;
        int totalLabelSegments = 0;

        for (int i = 0; i < levelBuckets.Count; i++)
        {
            var bucket = levelBuckets[i];
            var clustering = _spatialSorter.ClusterWithinLevel(bucket.Elements, tolerance);
            if (clustering.Rows.Count == 0)
            {
                continue;
            }

            var prepared = PrepareLevel(bucket, clustering, tolerance);
            preparedLevels.Add(prepared);

            totalSolidBandSegments += prepared.Clustering.Rows.Count * solidSegmentsPerBand;
            totalDetailedBandSegments += prepared.DetailedBandSegmentCount;
            totalColumnSegments += prepared.ColumnSegmentCount;
            totalSolidPathSegments += prepared.SolidPathSegmentCount;
            totalDetailedPathSegments += prepared.DetailedPathSegmentCount;
            totalArrowSegments += prepared.ArrowSegmentCount;
            totalDiamondMarkerSegments += prepared.DiamondMarkerSegmentCount;
            totalCrossMarkerSegments += prepared.CrossMarkerSegmentCount;
            totalLabelSegments += prepared.LabelSegmentCount;
        }

        if (preparedLevels.Count == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        DetailLevel detailLevel = SelectDetailLevel(
            budget,
            totalSolidBandSegments,
            totalDetailedBandSegments,
            totalColumnSegments,
            totalSolidPathSegments,
            totalDetailedPathSegments,
            totalArrowSegments,
            totalDiamondMarkerSegments,
            totalCrossMarkerSegments,
            totalLabelSegments,
            out bool isSimplified,
            out string? simplificationNote);

        var layers = new List<LevelPreviewLayer>(preparedLevels.Count);
        int totalEmitted = 0;

        for (int i = 0; i < preparedLevels.Count; i++)
        {
            if (detailLevel == DetailLevel.TruncatedBands && totalEmitted >= budget)
            {
                break;
            }

            var level = preparedLevels[i];
            int remainingBudget = budget - totalEmitted;
            var layer = EmitLayer(level, detailLevel, tolerance, remainingBudget);

            if (layer.Segments.Count > 0)
            {
                layers.Add(layer);
                totalEmitted += layer.Segments.Count;
            }
        }

        if (layers.Count == 0 || totalEmitted == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        return new ViewportPreviewScene(
            layers,
            totalEmitted,
            budget,
            isSimplified,
            simplificationNote);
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
    private static PreparedLevelData PrepareLevel(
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

        var ordered = new List<OrderedElementEntry>(bucket.Elements.Count);
        var xValues = new List<double>(bucket.Elements.Count);
        var bands = new BandGeometry[clustering.Rows.Count];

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
                ordered.Add(new OrderedElementEntry(planned, row.RowIndex, visualPos));
            }

            double centerY = (rowMinY + rowMaxY) * 0.5;
            double topY;
            double bottomY;
            if (tolerance > 1e-3)
            {
                double half = tolerance * 0.5;
                topY = centerY + half;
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

            bands[r] = new BandGeometry(centerY, topY, bottomY);
            if (topY > maxBandTop) maxBandTop = topY;
            if (topY > maxY) maxY = topY;
            if (bottomY < minBandBottom) minBandBottom = bottomY;
            if (bottomY < minY) minY = bottomY;
        }

        double spanX = maxX - minX;
        double spanY = maxY - minY;
        double levelSpan = Math.Max(spanX, spanY);

        double markerRadius = Clamp(levelSpan * 0.014, 180.0, 380.0);
        double startOuterRadius = markerRadius * 1.65;
        double digitHeight = markerRadius * 1.35;
        double digitWidth = digitHeight * 0.58;
        double digitSpacing = digitWidth * 0.35;

        double padX = spanX < 1e-3
            ? SingleElementHalfWidthMm
            : Clamp(spanX * 0.04, MinBandPaddingMm, MaxBandPaddingMm);
        double padY = tolerance > 1e-3
            ? Math.Min(300.0, Math.Max(100.0, tolerance * 0.5))
            : 200.0;

        double bandLeftX = minX - padX;
        double bandRightX = maxX + padX;
        double gridTopY = maxBandTop + padY;
        double gridBottomY = minBandBottom - padY;

        double maxLabelExtentX = markerRadius * 1.15 + 5 * (digitWidth + digitSpacing);
        double maxLabelExtentY = markerRadius * 0.55 + digitHeight;
        double marginX = Math.Max(startOuterRadius, maxLabelExtentX);
        double marginY = Math.Max(startOuterRadius, maxLabelExtentY);

        double layerMinX = Math.Min(bandLeftX, minX - marginX);
        double layerMaxX = Math.Max(bandRightX, maxX + marginX);
        double layerMinY = Math.Min(gridBottomY, minY - marginY);
        double layerMaxY = Math.Max(gridTopY, maxY + marginY);

        double elevationMm = bucket.LevelElevationMm ?? (ordered.Count > 0 ? zSum / ordered.Count : 0.0);

        double[] columnXs = BuildGridColumnXs(xValues, tolerance);
        int columnSegmentCount = 2 + columnXs.Length; // левая и правая внешние рамки + внутренние столбцы

        double bandWidth = bandRightX - bandLeftX;
        int detailedBandSegmentCount;
        if (tolerance > 1e-3)
        {
            ComputeDashPattern(bandWidth, bandWidth / 28.0, 250.0, 900.0, MaxBandDashes, out double dashLen, out double step);
            int dashesPerBoundary = CountDashedSegments(bandWidth, dashLen, step, MaxBandDashes);
            // На каждую полосу: 1 осевая + 2 пунктирные границы (верх и низ) + 2 боковых
            detailedBandSegmentCount = clustering.Rows.Count * (1 + 2 * dashesPerBoundary + 2);
        }
        else
        {
            detailedBandSegmentCount = clustering.Rows.Count;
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
                ComputeDashPattern(len, len / 24.0, 250.0, 800.0, MaxJumpDashes, out double dashLen, out double step);
                detailedPathCount += CountDashedSegments(len, dashLen, step, MaxJumpDashes);
            }

            if (len >= MinArrowSegmentLengthMm)
            {
                arrowCount += 2;
            }
        }

        // На каждый элемент в детальном режиме: 4 ребра ромба + 2 штриха перекрестия = 6; для #1 еще 4 ребра внешнего ромба.
        int diamondMarkerCount = ordered.Count * 6 + 4;
        int crossMarkerCount = ordered.Count * 2;

        int labelSegmentCount = 0;
        for (int i = 0; i < ordered.Count; i++)
        {
            labelSegmentCount += CountNumberLabelSegments(i + 1);
        }

        return new PreparedLevelData(
            bucket.LevelId,
            bucket.LevelName,
            elevationMm,
            clustering,
            bands,
            ordered,
            columnXs,
            bandLeftX,
            bandRightX,
            gridTopY,
            gridBottomY,
            layerMinX,
            layerMaxX,
            layerMinY,
            layerMaxY,
            markerRadius,
            startOuterRadius,
            digitHeight,
            digitWidth,
            digitSpacing,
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
        double clusterTol = Clamp(tolerance * 0.4, 150.0, 400.0);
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

    /// <summary>Выбирает максимальную ступень детализации, суммарно укладывающуюся в <paramref name="budget"/>.</summary>
    private static DetailLevel SelectDetailLevel(
        int budget,
        int solidBandSegments,
        int detailedBandSegments,
        int columnSegments,
        int solidPathSegments,
        int detailedPathSegments,
        int arrowSegments,
        int diamondMarkerSegments,
        int crossMarkerSegments,
        int labelSegments,
        out bool isSimplified,
        out string? simplificationNote)
    {
        int fullDetailedBase = detailedBandSegments + columnSegments + detailedPathSegments + arrowSegments + diamondMarkerSegments;
        if (fullDetailedBase + labelSegments <= budget)
        {
            isSimplified = false;
            simplificationNote = null;
            return DetailLevel.FullWithLabels;
        }

        isSimplified = true;

        if (fullDetailedBase <= budget)
        {
            simplificationNote = $"Сетка: без номеров у маркеров (лимит {budget} сегм.)";
            return DetailLevel.FullNoLabels;
        }

        if (solidBandSegments + solidPathSegments + crossMarkerSegments <= budget)
        {
            simplificationNote = $"Сетка: без стрелок, упрощённые маркеры (лимит {budget} сегм.)";
            return DetailLevel.CompactMarkers;
        }

        if (solidBandSegments + solidPathSegments <= budget)
        {
            simplificationNote = $"Сетка: полосы и маршрут без маркеров (лимит {budget} сегм.)";
            return DetailLevel.BandsAndPath;
        }

        if (solidBandSegments <= budget)
        {
            simplificationNote = $"Сетка: только полосы рядов (лимит {budget} сегм.)";
            return DetailLevel.BandsOnly;
        }

        simplificationNote = $"Сетка: показана часть линий рядов (лимит {budget} сегм.)";
        return DetailLevel.TruncatedBands;
    }

    /// <summary>Генерирует 2D-отрезки одного уровня в соответствии с выбранным <see cref="DetailLevel"/> и остатком бюджета.</summary>
    private static LevelPreviewLayer EmitLayer(
        PreparedLevelData level,
        DetailLevel detailLevel,
        double tolerance,
        int remainingBudget)
    {
        var segments = new List<PreviewSegment2D>();

        if (detailLevel == DetailLevel.TruncatedBands)
        {
            int maxRows = Math.Min(level.Bands.Length, remainingBudget);
            for (int r = 0; r < maxRows; r++)
            {
                var band = level.Bands[r];
                segments.Add(new PreviewSegment2D(
                    level.BandLeftX,
                    band.CenterYMm,
                    level.BandRightX,
                    band.CenterYMm,
                    PreviewLineKind.RowBandTop));
            }
        }
        else
        {
            bool dashedDetail = detailLevel is DetailLevel.FullWithLabels or DetailLevel.FullNoLabels;
            EmitBands(level, tolerance, dashedDetail, segments);

            if (dashedDetail)
            {
                EmitGridColumns(level, segments);
            }

            if (detailLevel is DetailLevel.FullWithLabels
                or DetailLevel.FullNoLabels
                or DetailLevel.CompactMarkers
                or DetailLevel.BandsAndPath)
            {
                EmitOrderPath(level, withArrows: dashedDetail, dashedJumps: dashedDetail, segments);
            }

            if (dashedDetail)
            {
                EmitDiamondMarkers(level, segments);
            }
            else if (detailLevel == DetailLevel.CompactMarkers)
            {
                EmitCrossMarkers(level, segments);
            }

            if (detailLevel == DetailLevel.FullWithLabels)
            {
                EmitOrderLabels(level, segments);
            }
        }

        return new LevelPreviewLayer(
            level.LevelId,
            level.LevelName,
            level.ElevationMm,
            level.LayerMinX,
            level.LayerMaxX,
            level.LayerMinY,
            level.LayerMaxY,
            level.Clustering.Rows.Count,
            level.OrderedElements.Count,
            segments);
    }

    /// <summary>
    /// Добавляет симметричные полосы рядов: осевую линию по центру ряда и (при допуске больше 0)
    /// верхнюю и нижнюю границы допуска ± Полоса / 2 (пунктирные в детальных режимах) с боковыми ограничителями.
    /// </summary>
    private static void EmitBands(
        PreparedLevelData level,
        double tolerance,
        bool dashedBoundaries,
        List<PreviewSegment2D> segments)
    {
        bool drawBox = tolerance > 1e-3;
        double bandWidth = level.BandRightX - level.BandLeftX;
        double dashLen = 0.0;
        double step = 0.0;
        if (drawBox && dashedBoundaries)
        {
            ComputeDashPattern(bandWidth, bandWidth / 28.0, 250.0, 900.0, MaxBandDashes, out dashLen, out step);
        }

        for (int r = 0; r < level.Bands.Length; r++)
        {
            var band = level.Bands[r];
            segments.Add(new PreviewSegment2D(
                level.BandLeftX,
                band.CenterYMm,
                level.BandRightX,
                band.CenterYMm,
                PreviewLineKind.RowBandTop));

            if (drawBox)
            {
                if (dashedBoundaries)
                {
                    EmitDashedLine(
                        level.BandLeftX,
                        band.TopYMm,
                        level.BandRightX,
                        band.TopYMm,
                        dashLen,
                        step,
                        MaxBandDashes,
                        PreviewLineKind.RowBandBottom,
                        segments);
                    EmitDashedLine(
                        level.BandLeftX,
                        band.BottomYMm,
                        level.BandRightX,
                        band.BottomYMm,
                        dashLen,
                        step,
                        MaxBandDashes,
                        PreviewLineKind.RowBandBottom,
                        segments);
                }
                else
                {
                    segments.Add(new PreviewSegment2D(
                        level.BandLeftX,
                        band.TopYMm,
                        level.BandRightX,
                        band.TopYMm,
                        PreviewLineKind.RowBandBottom));
                    segments.Add(new PreviewSegment2D(
                        level.BandLeftX,
                        band.BottomYMm,
                        level.BandRightX,
                        band.BottomYMm,
                        PreviewLineKind.RowBandBottom));
                }

                segments.Add(new PreviewSegment2D(
                    level.BandLeftX,
                    band.TopYMm,
                    level.BandLeftX,
                    band.BottomYMm,
                    PreviewLineKind.RowBandSide));
                segments.Add(new PreviewSegment2D(
                    level.BandRightX,
                    band.TopYMm,
                    level.BandRightX,
                    band.BottomYMm,
                    PreviewLineKind.RowBandSide));
            }
        }
    }

    /// <summary>Добавляет внешнюю рамку области нумерации и вертикальные линии столбцов сетки.</summary>
    private static void EmitGridColumns(PreparedLevelData level, List<PreviewSegment2D> segments)
    {
        segments.Add(new PreviewSegment2D(
            level.BandLeftX,
            level.GridBottomY,
            level.BandLeftX,
            level.GridTopY,
            PreviewLineKind.GridColumn));
        segments.Add(new PreviewSegment2D(
            level.BandRightX,
            level.GridBottomY,
            level.BandRightX,
            level.GridTopY,
            PreviewLineKind.GridColumn));

        for (int i = 0; i < level.ColumnXs.Length; i++)
        {
            double x = level.ColumnXs[i];
            segments.Add(new PreviewSegment2D(
                x,
                level.GridBottomY,
                x,
                level.GridTopY,
                PreviewLineKind.GridColumn));
        }
    }

    /// <summary>Добавляет ломаную маршрута нумерации (с пунктирными переносами рядов и адаптивными стрелками).</summary>
    private static void EmitOrderPath(
        PreparedLevelData level,
        bool withArrows,
        bool dashedJumps,
        List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        for (int i = 1; i < ordered.Count; i++)
        {
            var prev = ordered[i - 1];
            var curr = ordered[i];
            double x1 = prev.Position.X;
            double y1 = prev.Position.Y;
            double x2 = curr.Position.X;
            double y2 = curr.Position.Y;

            double dx = x2 - x1;
            double dy = y2 - y1;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < MinPathSegmentLengthMm)
            {
                continue;
            }

            bool sameRow = prev.RowIndex == curr.RowIndex;
            if (sameRow)
            {
                segments.Add(new PreviewSegment2D(x1, y1, x2, y2, PreviewLineKind.OrderPathInRow));
            }
            else if (dashedJumps)
            {
                ComputeDashPattern(len, len / 24.0, 250.0, 800.0, MaxJumpDashes, out double dashLen, out double step);
                EmitDashedLine(
                    x1,
                    y1,
                    x2,
                    y2,
                    dashLen,
                    step,
                    MaxJumpDashes,
                    PreviewLineKind.OrderPathRowJump,
                    segments);
            }
            else
            {
                segments.Add(new PreviewSegment2D(x1, y1, x2, y2, PreviewLineKind.OrderPathRowJump));
            }

            if (withArrows && len >= MinArrowSegmentLengthMm)
            {
                double ux = dx / len;
                double uy = dy / len;
                double nx = -uy;
                double ny = ux;

                double t = sameRow ? 0.62 : 0.52;
                double tipX = x1 + dx * t;
                double tipY = y1 + dy * t;
                double wingLen = Clamp(len * 0.14, 180.0, 420.0);
                double halfWidth = 0.55 * wingLen;

                double baseX = tipX - ux * wingLen;
                double baseY = tipY - uy * wingLen;

                segments.Add(new PreviewSegment2D(
                    tipX,
                    tipY,
                    baseX + nx * halfWidth,
                    baseY + ny * halfWidth,
                    PreviewLineKind.OrderArrow));
                segments.Add(new PreviewSegment2D(
                    tipX,
                    tipY,
                    baseX - nx * halfWidth,
                    baseY - ny * halfWidth,
                    PreviewLineKind.OrderArrow));
            }
        }
    }

    /// <summary>Добавляет ромбовидные маркеры с внутренним перекрестием опорной точки (и внешним ромбом для #1).</summary>
    private static void EmitDiamondMarkers(PreparedLevelData level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        double r = level.MarkerRadiusMm;
        double crossR = r * 0.65;

        for (int i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            bool isStart = i == 0;
            PreviewLineKind kind = ResolveMarkerKind(entry.Planned.Status, isStart);

            double x = entry.Position.X;
            double y = entry.Position.Y;
            AddDiamond(segments, x, y, r, kind);
            segments.Add(new PreviewSegment2D(x - crossR, y, x + crossR, y, kind));
            segments.Add(new PreviewSegment2D(x, y - crossR, x, y + crossR, kind));

            if (isStart)
            {
                AddDiamond(segments, x, y, level.StartOuterRadiusMm, PreviewLineKind.MarkerStart);
            }
        }
    }

    /// <summary>Добавляет компактные крестообразные маркеры (2 отрезка на элемент при первом упрощении маркеров).</summary>
    private static void EmitCrossMarkers(PreparedLevelData level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        double crossR = level.MarkerRadiusMm * 0.6;
        for (int i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            PreviewLineKind kind = ResolveMarkerKind(entry.Planned.Status, isStart: i == 0);
            double x = entry.Position.X;
            double y = entry.Position.Y;

            segments.Add(new PreviewSegment2D(x - crossR, y, x + crossR, y, kind));
            segments.Add(new PreviewSegment2D(x, y - crossR, x, y + crossR, kind));
        }
    }

    /// <summary>Добавляет векторные порядковые номера (1, 2, 3...) рядом с каждым маркером на уровне.</summary>
    private static void EmitOrderLabels(PreparedLevelData level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        double offsetX = level.MarkerRadiusMm * 1.15;
        double offsetY = level.MarkerRadiusMm * 0.55;
        double w = level.DigitWidthMm;
        double h = level.DigitHeightMm;
        double advance = w + level.DigitSpacingMm;

        for (int i = 0; i < ordered.Count; i++)
        {
            var pos = ordered[i].Position;
            string text = (i + 1).ToString(CultureInfo.InvariantCulture);
            double x = pos.X + offsetX;
            double y = pos.Y + offsetY;

            for (int d = 0; d < text.Length; d++)
            {
                EmitDigit(text[d], x + d * advance, y, w, h, segments);
            }
        }
    }

    /// <summary>Рассчитывает длину штриха и шаг пунктира, равномерно покрывающего длину <paramref name="totalLength"/>.</summary>
    private static void ComputeDashPattern(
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
    private static int CountDashedSegments(double totalLength, double dashLen, double step, int maxDashes)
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
    private static void EmitDashedLine(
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

    /// <summary>Возвращает точное количество векторных штрихов для числа <paramref name="number"/>.</summary>
    private static int CountNumberLabelSegments(int number)
    {
        string text = number.ToString(CultureInfo.InvariantCulture);
        int total = 0;
        for (int i = 0; i < text.Length; i++)
        {
            total += GetDigitSegmentCount(text[i]);
        }
        return total;
    }

    /// <summary>Возвращает число штрихов для одной цифры (соответствует <see cref="EmitDigit"/>).</summary>
    private static int GetDigitSegmentCount(char digit) => digit switch
    {
        '0' => 4,
        '1' => 2,
        '2' => 5,
        '3' => 4,
        '4' => 3,
        '5' => 5,
        '6' => 5,
        '7' => 2,
        '8' => 5,
        '9' => 5,
        _ => 0
    };

    /// <summary>Добавляет векторные штрихи одной десятичной цифры в левом нижнем углу (<paramref name="x"/>, <paramref name="y"/>).</summary>
    private static void EmitDigit(
        char digit,
        double x,
        double y,
        double w,
        double h,
        List<PreviewSegment2D> segments)
    {
        double midY = y + h * 0.5;
        double topY = y + h;
        double rightX = x + w;

        switch (digit)
        {
            case '0':
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, y, PreviewLineKind.OrderLabel));
                break;
            case '1':
                double cx = x + w * 0.5;
                segments.Add(new PreviewSegment2D(cx, y, cx, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x + w * 0.2, y + h * 0.8, cx, topY, PreviewLineKind.OrderLabel));
                break;
            case '2':
                segments.Add(new PreviewSegment2D(x, topY, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, midY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, x, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                break;
            case '3':
                segments.Add(new PreviewSegment2D(x, topY, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                break;
            case '4':
                segments.Add(new PreviewSegment2D(x, topY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, rightX, y, PreviewLineKind.OrderLabel));
                break;
            case '5':
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, midY, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, x, y, PreviewLineKind.OrderLabel));
                break;
            case '6':
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, midY, x, midY, PreviewLineKind.OrderLabel));
                break;
            case '7':
                segments.Add(new PreviewSegment2D(x, topY, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x + w * 0.35, y, PreviewLineKind.OrderLabel));
                break;
            case '8':
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                break;
            case '9':
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                break;
        }
    }

    /// <summary>Добавляет 4 ребра ромба с центром (<paramref name="cx"/>, <paramref name="cy"/>) и полудиагональю <paramref name="r"/>.</summary>
    private static void AddDiamond(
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

    /// <summary>Определяет тип маркера по статусу элемента в плане нумерации и признаку стартового элемента уровня.</summary>
    private static PreviewLineKind ResolveMarkerKind(PlannedElementStatus status, bool isStart)
    {
        return status switch
        {
            PlannedElementStatus.ConflictSkipped or PlannedElementStatus.ConflictAllowed => PreviewLineKind.MarkerConflict,
            PlannedElementStatus.ReadOnlySkipped => PreviewLineKind.MarkerReadOnly,
            _ => isStart ? PreviewLineKind.MarkerStart : PreviewLineKind.MarkerNormal
        };
    }

    /// <summary>Локальный Clamp для совместимости с .NET Framework 4.8 (где нет Math.Clamp).</summary>
    private static double Clamp(double value, double min, double max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }

    /// <summary>Ступени прогрессивного упрощения сцены при нехватке бюджета сегментов.</summary>
    private enum DetailLevel
    {
        FullWithLabels = 0,
        FullNoLabels = 1,
        CompactMarkers = 2,
        BandsAndPath = 3,
        BandsOnly = 4,
        TruncatedBands = 5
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

    /// <summary>Позиционированный элемент в окончательном порядке нумерации с индексом своего ряда.</summary>
    private readonly record struct OrderedElementEntry(
        PlannedElementNumber Planned,
        int RowIndex,
        Point3D Position);

    /// <summary>Симметричные вертикальные границы полосы одного ряда (осевая линия и верхняя/нижняя границы допуска).</summary>
    private readonly record struct BandGeometry(double CenterYMm, double TopYMm, double BottomYMm);

    /// <summary>Предварительно вычисленные данные уровня для оценки бюджета и генерации 2D-отрезков.</summary>
    private sealed record PreparedLevelData(
        long? LevelId,
        string LevelName,
        double ElevationMm,
        SpatialLevelClustering Clustering,
        BandGeometry[] Bands,
        List<OrderedElementEntry> OrderedElements,
        double[] ColumnXs,
        double BandLeftX,
        double BandRightX,
        double GridTopY,
        double GridBottomY,
        double LayerMinX,
        double LayerMaxX,
        double LayerMinY,
        double LayerMaxY,
        double MarkerRadiusMm,
        double StartOuterRadiusMm,
        double DigitHeightMm,
        double DigitWidthMm,
        double DigitSpacingMm,
        int DetailedBandSegmentCount,
        int ColumnSegmentCount,
        int SolidPathSegmentCount,
        int DetailedPathSegmentCount,
        int ArrowSegmentCount,
        int DiamondMarkerSegmentCount,
        int CrossMarkerSegmentCount,
        int LabelSegmentCount);
}
