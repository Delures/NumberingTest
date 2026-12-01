using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Строит детерминированную сцену предпросмотра полос рядов, маршрута нумерации
/// и маркеров элементов с прогрессивным упрощением под заданный бюджет сегментов.
/// </summary>
/// <remarks>
/// Чтобы предпросмотр оставался отзывчивым на больших моделях и гарантированно помещался в 16-битный
/// <c>IndexBuffer</c> DirectContext3D, при превышении бюджета <c>maxTotalSegments</c> последовательно
/// отключаются тяжелые детали в 5 ступеней:
/// 1) Full — полосы, маршрут, стрелки и ромбы (двойной ромб на #1);
/// 2) CompactMarkers — полосы, маршрут и кресты вместо ромбов и стрелок;
/// 3) BandsAndPath — полосы и маршрут без маркеров;
/// 4) BandsOnly — только полосы рядов;
/// 5) TruncatedBands — только верхние линии полос до исчерпания бюджета.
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
    private const double DiamondRadiusMm = 120.0;
    private const double StartOuterDiamondRadiusMm = 190.0;
    private const double CrossRadiusMm = 100.0;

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

        int segmentsPerBand = tolerance > 1e-3 ? 4 : 1;
        var preparedLevels = new List<PreparedLevelData>(levelBuckets.Count);

        int totalBandSegments = 0;
        int totalPathSegments = 0;
        int totalArrowSegments = 0;
        int totalPositionedCount = 0;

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

            totalBandSegments += prepared.Clustering.Rows.Count * segmentsPerBand;
            totalPathSegments += prepared.PathSegmentCount;
            totalArrowSegments += prepared.ArrowSegmentCount;
            totalPositionedCount += prepared.OrderedElements.Count;
        }

        if (preparedLevels.Count == 0)
        {
            return ViewportPreviewScene.Empty;
        }

        int diamondMarkerSegments = 4 * totalPositionedCount + 4 * preparedLevels.Count;
        int crossMarkerSegments = 2 * totalPositionedCount;

        DetailLevel detailLevel = SelectDetailLevel(
            budget,
            totalBandSegments,
            totalPathSegments,
            totalArrowSegments,
            diamondMarkerSegments,
            crossMarkerSegments,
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

    /// <summary>Вычисляет габариты слоя уровня, отступы полос, отметку и количество сегментов маршрута/стрелок.</summary>
    private static PreparedLevelData PrepareLevel(
        LevelBucket bucket,
        SpatialLevelClustering clustering,
        double tolerance)
    {
        double minX = double.MaxValue;
        double maxX = double.MinValue;
        double minY = double.MaxValue;
        double maxY = double.MinValue;
        double zSum = 0.0;

        var ordered = new List<OrderedElementEntry>(bucket.Elements.Count);

        for (int r = 0; r < clustering.Rows.Count; r++)
        {
            var row = clustering.Rows[r];
            if (row.AnchorYMm > maxY)
            {
                maxY = row.AnchorYMm;
            }

            double bandBottom = tolerance > 1e-3 ? row.BandBottomYMm : row.AnchorYMm;
            if (bandBottom < minY)
            {
                minY = bandBottom;
            }

            for (int c = 0; c < row.Elements.Count; c++)
            {
                var elem = row.Elements[c];
                var pos = elem.Position!.Value;
                if (pos.X < minX) minX = pos.X;
                if (pos.X > maxX) maxX = pos.X;
                if (pos.Y < minY) minY = pos.Y;
                if (pos.Y > maxY) maxY = pos.Y;
                zSum += pos.Z;

                var planned = bucket.PlannedById[elem.Id];
                ordered.Add(new OrderedElementEntry(planned, row.RowIndex, pos));
            }
        }

        double spanX = maxX - minX;
        double padX = spanX < 1e-3
            ? SingleElementHalfWidthMm
            : Clamp(spanX * 0.04, MinBandPaddingMm, MaxBandPaddingMm);

        double bandLeftX = minX - padX;
        double bandRightX = maxX + padX;
        double layerMinX = Math.Min(bandLeftX, minX - StartOuterDiamondRadiusMm);
        double layerMaxX = Math.Max(bandRightX, maxX + StartOuterDiamondRadiusMm);
        double layerMinY = minY - StartOuterDiamondRadiusMm;
        double layerMaxY = maxY + StartOuterDiamondRadiusMm;

        double elevationMm = bucket.LevelElevationMm ?? (ordered.Count > 0 ? zSum / ordered.Count : 0.0);

        int pathCount = 0;
        int arrowCount = 0;
        for (int i = 1; i < ordered.Count; i++)
        {
            var prev = ordered[i - 1].Position;
            var curr = ordered[i].Position;
            double dx = curr.X - prev.X;
            double dy = curr.Y - prev.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len >= MinPathSegmentLengthMm)
            {
                pathCount++;
                if (len >= MinArrowSegmentLengthMm)
                {
                    arrowCount += 2;
                }
            }
        }

        return new PreparedLevelData(
            bucket.LevelId,
            bucket.LevelName,
            elevationMm,
            clustering,
            ordered,
            bandLeftX,
            bandRightX,
            layerMinX,
            layerMaxX,
            layerMinY,
            layerMaxY,
            pathCount,
            arrowCount);
    }

    /// <summary>Выбирает максимальный уровень детализации, суммарно укладывающийся в <paramref name="budget"/>.</summary>
    private static DetailLevel SelectDetailLevel(
        int budget,
        int bandSegments,
        int pathSegments,
        int arrowSegments,
        int diamondSegments,
        int crossSegments,
        out bool isSimplified,
        out string? simplificationNote)
    {
        if (bandSegments + pathSegments + arrowSegments + diamondSegments <= budget)
        {
            isSimplified = false;
            simplificationNote = null;
            return DetailLevel.Full;
        }

        isSimplified = true;

        if (bandSegments + pathSegments + crossSegments <= budget)
        {
            simplificationNote = $"Сетка: без стрелок, упрощённые маркеры (лимит {budget} сегм.)";
            return DetailLevel.CompactMarkers;
        }

        if (bandSegments + pathSegments <= budget)
        {
            simplificationNote = $"Сетка: полосы и маршрут без маркеров (лимит {budget} сегм.)";
            return DetailLevel.BandsAndPath;
        }

        if (bandSegments <= budget)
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
            int maxRows = Math.Min(level.Clustering.Rows.Count, remainingBudget);
            for (int r = 0; r < maxRows; r++)
            {
                var row = level.Clustering.Rows[r];
                segments.Add(new PreviewSegment2D(
                    level.BandLeftX,
                    row.AnchorYMm,
                    level.BandRightX,
                    row.AnchorYMm,
                    PreviewLineKind.RowBandTop));
            }
        }
        else
        {
            EmitBands(level, tolerance, segments);

            if (detailLevel is DetailLevel.Full or DetailLevel.CompactMarkers or DetailLevel.BandsAndPath)
            {
                bool withArrows = detailLevel == DetailLevel.Full;
                EmitOrderPath(level, withArrows, segments);
            }

            if (detailLevel == DetailLevel.Full)
            {
                EmitDiamondMarkers(level, segments);
            }
            else if (detailLevel == DetailLevel.CompactMarkers)
            {
                EmitCrossMarkers(level, segments);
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

    /// <summary>Добавляет горизонтальные полосы рядов (полный прямоугольник при допуске больше 0 или только верхнюю линию при 0).</summary>
    private static void EmitBands(PreparedLevelData level, double tolerance, List<PreviewSegment2D> segments)
    {
        bool drawBox = tolerance > 1e-3;
        for (int r = 0; r < level.Clustering.Rows.Count; r++)
        {
            var row = level.Clustering.Rows[r];
            double topY = row.AnchorYMm;
            segments.Add(new PreviewSegment2D(
                level.BandLeftX,
                topY,
                level.BandRightX,
                topY,
                PreviewLineKind.RowBandTop));

            if (drawBox)
            {
                double bottomY = row.BandBottomYMm;
                segments.Add(new PreviewSegment2D(
                    level.BandLeftX,
                    bottomY,
                    level.BandRightX,
                    bottomY,
                    PreviewLineKind.RowBandBottom));
                segments.Add(new PreviewSegment2D(
                    level.BandLeftX,
                    topY,
                    level.BandLeftX,
                    bottomY,
                    PreviewLineKind.RowBandSide));
                segments.Add(new PreviewSegment2D(
                    level.BandRightX,
                    topY,
                    level.BandRightX,
                    bottomY,
                    PreviewLineKind.RowBandSide));
            }
        }
    }

    /// <summary>Добавляет ломаную маршрута нумерации между соседними элементами и (при <paramref name="withArrows"/>) стрелки направления.</summary>
    private static void EmitOrderPath(PreparedLevelData level, bool withArrows, List<PreviewSegment2D> segments)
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

            var kind = prev.RowIndex == curr.RowIndex
                ? PreviewLineKind.OrderPathInRow
                : PreviewLineKind.OrderPathRowJump;
            segments.Add(new PreviewSegment2D(x1, y1, x2, y2, kind));

            if (withArrows && len >= MinArrowSegmentLengthMm)
            {
                double ux = dx / len;
                double uy = dy / len;
                double nx = -uy;
                double ny = ux;

                double tipX = x1 + dx * 0.65;
                double tipY = y1 + dy * 0.65;
                double wingLen = Clamp(len * 0.14, 90.0, 220.0);
                double halfWidth = 0.45 * wingLen;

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

    /// <summary>Добавляет ромбовидные маркеры элементов (для первого элемента уровня добавляется внешний контур #1).</summary>
    private static void EmitDiamondMarkers(PreparedLevelData level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        for (int i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            bool isStart = i == 0;
            PreviewLineKind kind = ResolveMarkerKind(entry.Planned.Status, isStart);

            double x = entry.Position.X;
            double y = entry.Position.Y;
            AddDiamond(segments, x, y, DiamondRadiusMm, kind);

            if (isStart)
            {
                AddDiamond(segments, x, y, StartOuterDiamondRadiusMm, PreviewLineKind.MarkerStart);
            }
        }
    }

    /// <summary>Добавляет компактные крестообразные маркеры (2 отрезка на элемент вместо 4 при первом уровне упрощения).</summary>
    private static void EmitCrossMarkers(PreparedLevelData level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        for (int i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            PreviewLineKind kind = ResolveMarkerKind(entry.Planned.Status, isStart: i == 0);
            double x = entry.Position.X;
            double y = entry.Position.Y;

            segments.Add(new PreviewSegment2D(x - CrossRadiusMm, y, x + CrossRadiusMm, y, kind));
            segments.Add(new PreviewSegment2D(x, y - CrossRadiusMm, x, y + CrossRadiusMm, kind));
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
        Full = 0,
        CompactMarkers = 1,
        BandsAndPath = 2,
        BandsOnly = 3,
        TruncatedBands = 4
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

    /// <summary>Предварительно вычисленные данные уровня для оценки бюджета и генерации 2D-отрезков.</summary>
    private sealed record PreparedLevelData(
        long? LevelId,
        string LevelName,
        double ElevationMm,
        SpatialLevelClustering Clustering,
        List<OrderedElementEntry> OrderedElements,
        double BandLeftX,
        double BandRightX,
        double LayerMinX,
        double LayerMaxX,
        double LayerMinY,
        double LayerMaxY,
        int PathSegmentCount,
        int ArrowSegmentCount);
}
