using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services.Preview;

/// <summary>
/// Генерирует 2D-отрезки предпросмотра для одного уровня (<see cref="LevelPreviewLayer"/>)
/// в соответствии с выбранным уровнем детализации <see cref="PreviewDetailLevel"/>.
/// </summary>
internal static class PreviewLayerSegmentEmitter
{
    /// <summary>Строит слой 2D-отрезков уровня в пределах <paramref name="remainingBudget"/>.</summary>
    public static LevelPreviewLayer EmitLayer(
        PreparedPreviewLevel level,
        PreviewDetailLevel detailLevel,
        double tolerance,
        int remainingBudget)
    {
        var segments = new List<PreviewSegment2D>();

        if (detailLevel == PreviewDetailLevel.TruncatedBands)
        {
            EmitTruncatedBands(level, remainingBudget, segments);
        }
        else
        {
            bool dashedDetail = detailLevel is PreviewDetailLevel.FullWithLabels or PreviewDetailLevel.FullNoLabels;
            EmitBands(level, tolerance, dashedDetail, segments);

            if (dashedDetail)
            {
                EmitGridColumns(level, segments);
            }

            if (detailLevel is PreviewDetailLevel.FullWithLabels
                or PreviewDetailLevel.FullNoLabels
                or PreviewDetailLevel.CompactMarkers
                or PreviewDetailLevel.BandsAndPath)
            {
                EmitOrderPath(level, withArrows: dashedDetail, dashedJumps: dashedDetail, segments);
            }

            if (dashedDetail)
            {
                EmitDiamondMarkers(level, segments);
            }
            else if (detailLevel == PreviewDetailLevel.CompactMarkers)
            {
                EmitCrossMarkers(level, segments);
            }

            if (detailLevel == PreviewDetailLevel.FullWithLabels)
            {
                EmitOrderLabels(level, segments);
            }
        }

        return new LevelPreviewLayer(
            level.LevelId,
            level.LevelName,
            level.ElevationMm,
            level.Bounds.LayerMinX,
            level.Bounds.LayerMaxX,
            level.Bounds.LayerMinY,
            level.Bounds.LayerMaxY,
            level.RowCount,
            level.OrderedElements.Count,
            segments);
    }

    /// <summary>Выводит только осевые линии первых рядов до исчерпания остатка бюджета.</summary>
    private static void EmitTruncatedBands(
        PreparedPreviewLevel level,
        int remainingBudget,
        List<PreviewSegment2D> segments)
    {
        int maxRows = Math.Min(level.Bands.Length, remainingBudget);
        for (int r = 0; r < maxRows; r++)
        {
            var band = level.Bands[r];
            segments.Add(new PreviewSegment2D(
                level.Bounds.BandLeftX,
                band.CenterYMm,
                level.Bounds.BandRightX,
                band.CenterYMm,
                PreviewLineKind.RowBandTop));
        }
    }

    /// <summary>
    /// Добавляет симметричные полосы рядов: осевую линию по центру ряда и (при допуске больше 0)
    /// верхнюю и нижнюю границы допуска ± Полоса / 2 (пунктирные в детальных режимах) с боковыми ограничителями.
    /// </summary>
    private static void EmitBands(
        PreparedPreviewLevel level,
        double tolerance,
        bool dashedBoundaries,
        List<PreviewSegment2D> segments)
    {
        bool drawBox = tolerance > 1e-3;
        double bandLeftX = level.Bounds.BandLeftX;
        double bandRightX = level.Bounds.BandRightX;
        double bandWidth = bandRightX - bandLeftX;
        double dashLen = 0.0;
        double step = 0.0;

        if (drawBox && dashedBoundaries)
        {
            PreviewGeometryPrimitives.ComputeDashPattern(
                bandWidth,
                bandWidth / 28.0,
                250.0,
                900.0,
                PreviewLevelLayoutCalculator.MaxBandDashes,
                out dashLen,
                out step);
        }

        for (int r = 0; r < level.Bands.Length; r++)
        {
            var band = level.Bands[r];
            segments.Add(new PreviewSegment2D(
                bandLeftX,
                band.CenterYMm,
                bandRightX,
                band.CenterYMm,
                PreviewLineKind.RowBandTop));

            if (!drawBox)
            {
                continue;
            }

            if (dashedBoundaries)
            {
                PreviewGeometryPrimitives.EmitDashedLine(
                    bandLeftX,
                    band.TopYMm,
                    bandRightX,
                    band.TopYMm,
                    dashLen,
                    step,
                    PreviewLevelLayoutCalculator.MaxBandDashes,
                    PreviewLineKind.RowBandBottom,
                    segments);
                PreviewGeometryPrimitives.EmitDashedLine(
                    bandLeftX,
                    band.BottomYMm,
                    bandRightX,
                    band.BottomYMm,
                    dashLen,
                    step,
                    PreviewLevelLayoutCalculator.MaxBandDashes,
                    PreviewLineKind.RowBandBottom,
                    segments);
            }
            else
            {
                segments.Add(new PreviewSegment2D(
                    bandLeftX,
                    band.TopYMm,
                    bandRightX,
                    band.TopYMm,
                    PreviewLineKind.RowBandBottom));
                segments.Add(new PreviewSegment2D(
                    bandLeftX,
                    band.BottomYMm,
                    bandRightX,
                    band.BottomYMm,
                    PreviewLineKind.RowBandBottom));
            }

            segments.Add(new PreviewSegment2D(
                bandLeftX,
                band.TopYMm,
                bandLeftX,
                band.BottomYMm,
                PreviewLineKind.RowBandSide));
            segments.Add(new PreviewSegment2D(
                bandRightX,
                band.TopYMm,
                bandRightX,
                band.BottomYMm,
                PreviewLineKind.RowBandSide));
        }
    }

    /// <summary>Добавляет внешнюю рамку области нумерации и вертикальные линии столбцов сетки.</summary>
    private static void EmitGridColumns(PreparedPreviewLevel level, List<PreviewSegment2D> segments)
    {
        var bounds = level.Bounds;
        segments.Add(new PreviewSegment2D(
            bounds.BandLeftX,
            bounds.GridBottomY,
            bounds.BandLeftX,
            bounds.GridTopY,
            PreviewLineKind.GridColumn));
        segments.Add(new PreviewSegment2D(
            bounds.BandRightX,
            bounds.GridBottomY,
            bounds.BandRightX,
            bounds.GridTopY,
            PreviewLineKind.GridColumn));

        for (int i = 0; i < level.ColumnXs.Length; i++)
        {
            double x = level.ColumnXs[i];
            segments.Add(new PreviewSegment2D(
                x,
                bounds.GridBottomY,
                x,
                bounds.GridTopY,
                PreviewLineKind.GridColumn));
        }
    }

    /// <summary>Добавляет ломаную маршрута нумерации (с пунктирными переносами рядов и адаптивными стрелками).</summary>
    private static void EmitOrderPath(
        PreparedPreviewLevel level,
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
            if (len < PreviewLevelLayoutCalculator.MinPathSegmentLengthMm)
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
                PreviewGeometryPrimitives.ComputeDashPattern(
                    len,
                    len / 24.0,
                    250.0,
                    800.0,
                    PreviewLevelLayoutCalculator.MaxJumpDashes,
                    out double dashLen,
                    out double step);
                PreviewGeometryPrimitives.EmitDashedLine(
                    x1,
                    y1,
                    x2,
                    y2,
                    dashLen,
                    step,
                    PreviewLevelLayoutCalculator.MaxJumpDashes,
                    PreviewLineKind.OrderPathRowJump,
                    segments);
            }
            else
            {
                segments.Add(new PreviewSegment2D(x1, y1, x2, y2, PreviewLineKind.OrderPathRowJump));
            }

            if (withArrows && len >= PreviewLevelLayoutCalculator.MinArrowSegmentLengthMm)
            {
                EmitArrowHead(x1, y1, dx, dy, len, sameRow, segments);
            }
        }
    }

    /// <summary>Добавляет два крыла стрелки на участке маршрута нумерации.</summary>
    private static void EmitArrowHead(
        double x1,
        double y1,
        double dx,
        double dy,
        double len,
        bool sameRow,
        List<PreviewSegment2D> segments)
    {
        double ux = dx / len;
        double uy = dy / len;
        double nx = -uy;
        double ny = ux;

        double t = sameRow ? 0.62 : 0.52;
        double tipX = x1 + dx * t;
        double tipY = y1 + dy * t;
        double wingLen = PreviewGeometryPrimitives.Clamp(len * 0.14, 180.0, 420.0);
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

    /// <summary>Добавляет ромбовидные маркеры с внутренним перекрестием опорной точки (и внешним ромбом для #1).</summary>
    private static void EmitDiamondMarkers(PreparedPreviewLevel level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        double r = level.Sizing.MarkerRadiusMm;
        double crossR = r * 0.65;

        for (int i = 0; i < ordered.Count; i++)
        {
            var entry = ordered[i];
            bool isStart = i == 0;
            PreviewLineKind kind = ResolveMarkerKind(entry.Planned.Status, isStart);

            double x = entry.Position.X;
            double y = entry.Position.Y;
            PreviewGeometryPrimitives.AddDiamond(segments, x, y, r, kind);
            segments.Add(new PreviewSegment2D(x - crossR, y, x + crossR, y, kind));
            segments.Add(new PreviewSegment2D(x, y - crossR, x, y + crossR, kind));

            if (isStart)
            {
                PreviewGeometryPrimitives.AddDiamond(
                    segments,
                    x,
                    y,
                    level.Sizing.StartOuterRadiusMm,
                    PreviewLineKind.MarkerStart);
            }
        }
    }

    /// <summary>Добавляет компактные крестообразные маркеры (2 отрезка на элемент при первом упрощении маркеров).</summary>
    private static void EmitCrossMarkers(PreparedPreviewLevel level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        double crossR = level.Sizing.MarkerRadiusMm * 0.6;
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
    private static void EmitOrderLabels(PreparedPreviewLevel level, List<PreviewSegment2D> segments)
    {
        var ordered = level.OrderedElements;
        double offsetX = level.Sizing.MarkerRadiusMm * 1.15;
        double offsetY = level.Sizing.MarkerRadiusMm * 0.55;

        for (int i = 0; i < ordered.Count; i++)
        {
            var pos = ordered[i].Position;
            PreviewVectorFont.EmitNumber(
                i + 1,
                pos.X + offsetX,
                pos.Y + offsetY,
                level.Sizing.DigitWidthMm,
                level.Sizing.DigitHeightMm,
                level.Sizing.DigitSpacingMm,
                segments);
        }
    }

    /// <summary>Определяет тип маркера по статусу элемента в плане нумерации и признаку стартового элемента уровня.</summary>
    private static PreviewLineKind ResolveMarkerKind(PlannedElementStatus status, bool isStart) => status switch
    {
        PlannedElementStatus.ConflictSkipped or PlannedElementStatus.ConflictAllowed => PreviewLineKind.MarkerConflict,
        PlannedElementStatus.ReadOnlySkipped => PreviewLineKind.MarkerReadOnly,
        _ => isStart ? PreviewLineKind.MarkerStart : PreviewLineKind.MarkerNormal
    };
}
