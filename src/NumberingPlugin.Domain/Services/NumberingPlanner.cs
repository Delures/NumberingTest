using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Строит детерминированный план нумерации:
/// группирует по уровням (сначала размещенные по отметке, затем без уровня),
/// сбрасывает счетчик на каждом уровне, применяет пространственную сортировку
/// и проверяет конфликты с элементами той же категории вне охвата.
/// </summary>
public sealed class NumberingPlanner : INumberingPlanner
{
    private readonly ISpatialSorter _spatialSorter;

    public NumberingPlanner(ISpatialSorter spatialSorter)
    {
        _spatialSorter = spatialSorter;
    }

    public NumberingPlan BuildPlan(
        IReadOnlyList<ElementSnapshot> allCategoryElements,
        IReadOnlyList<ElementSnapshot> scopedElements,
        NumberingTemplate template,
        ConflictResolutionMode conflictMode,
        double rowToleranceMm = 500.0,
        int startNumber = 1)
    {
        if (scopedElements.Count == 0)
        {
            return new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0, 0);
        }

        var scopedIds = new HashSet<long>();
        for (int i = 0; i < scopedElements.Count; i++)
        {
            scopedIds.Add(scopedElements[i].Id);
        }

        // Карта номеров, уже занятых элементами той же категории вне текущего охвата.
        var outsideOccupied = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < allCategoryElements.Count; i++)
        {
            var elem = allCategoryElements[i];
            if (scopedIds.Contains(elem.Id) || string.IsNullOrWhiteSpace(elem.CurrentValue))
            {
                continue;
            }

            string value = elem.CurrentValue.Trim();
            if (!outsideOccupied.TryGetValue(value, out var ids))
            {
                ids = new List<long>(1);
                outsideOccupied[value] = ids;
            }
            ids.Add(elem.Id);
        }

        var levelGroups = GroupAndOrderLevels(scopedElements);
        var plannedItems = new List<PlannedElementNumber>(scopedElements.Count);
        var assignedInPlan = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int toWriteCount = 0;
        int unchangedCount = 0;
        int conflictCount = 0;
        int skippedCount = 0;
        int autoShiftedCount = 0;
        int initialCounter = Math.Max(1, startNumber);

        for (int g = 0; g < levelGroups.Count; g++)
        {
            var group = levelGroups[g];
            var sortedElements = _spatialSorter.SortWithinLevel(group.Elements, rowToleranceMm);
            int counter = initialCounter;

            for (int i = 0; i < sortedElements.Count; i++)
            {
                var element = sortedElements[i];
                var planned = PlanSingleElement(
                    element,
                    template,
                    conflictMode,
                    outsideOccupied,
                    assignedInPlan,
                    ref counter);

                plannedItems.Add(planned);

                switch (planned.Status)
                {
                    case PlannedElementStatus.Unchanged:
                        unchangedCount++;
                        break;
                    case PlannedElementStatus.WillUpdate:
                        toWriteCount++;
                        break;
                    case PlannedElementStatus.ConflictAllowed:
                        toWriteCount++;
                        conflictCount++;
                        break;
                    case PlannedElementStatus.ConflictSkipped:
                        skippedCount++;
                        conflictCount++;
                        break;
                    case PlannedElementStatus.AutoShifted:
                        if (!string.Equals(planned.PlannedValue, element.CurrentValue, StringComparison.Ordinal))
                        {
                            toWriteCount++;
                        }
                        else
                        {
                            unchangedCount++;
                        }
                        autoShiftedCount++;
                        break;
                    case PlannedElementStatus.ReadOnlySkipped:
                        skippedCount++;
                        break;
                }
            }
        }

        return new NumberingPlan(
            plannedItems,
            toWriteCount,
            unchangedCount,
            conflictCount,
            skippedCount,
            autoShiftedCount);
    }

    private static PlannedElementNumber PlanSingleElement(
        ElementSnapshot element,
        NumberingTemplate template,
        ConflictResolutionMode conflictMode,
        Dictionary<string, List<long>> outsideOccupied,
        HashSet<string> assignedInPlan,
        ref int counter)
    {
        if (element.IsParameterReadOnly)
        {
            string slotCandidate = template.Format(element.TemplateLevelName, counter);
            counter++;
            string reason = element.ReadOnlyReason ?? "Параметр только для чтения";
            return new PlannedElementNumber(
                element,
                element.CurrentValue,
                PlannedElementStatus.ReadOnlySkipped,
                false,
                Array.Empty<long>(),
                $"{reason} (пропущен слот {slotCandidate})");
        }

        if (conflictMode == ConflictResolutionMode.SkipOccupiedNumbers)
        {
            var skippedOccupiedIds = new List<long>();
            bool shifted = false;
            string candidate = template.Format(element.TemplateLevelName, counter);

            while (outsideOccupied.TryGetValue(candidate, out var ids) || assignedInPlan.Contains(candidate))
            {
                shifted = true;
                if (ids is not null)
                {
                    for (int k = 0; k < ids.Count; k++)
                    {
                        if (!skippedOccupiedIds.Contains(ids[k]))
                        {
                            skippedOccupiedIds.Add(ids[k]);
                        }
                    }
                }

                counter++;
                candidate = template.Format(element.TemplateLevelName, counter);
            }

            assignedInPlan.Add(candidate);
            counter++;

            if (shifted)
            {
                string? note = skippedOccupiedIds.Count > 0
                    ? $"Автосдвиг: пропущены занятые номера (ID вне охвата: {string.Join(", ", skippedOccupiedIds)})"
                    : "Автосдвиг: пропущен дубликат внутри плана";

                return new PlannedElementNumber(
                    element,
                    candidate,
                    PlannedElementStatus.AutoShifted,
                    false,
                    skippedOccupiedIds,
                    note);
            }

            bool isSame = string.Equals(element.CurrentValue, candidate, StringComparison.Ordinal);
            return new PlannedElementNumber(
                element,
                candidate,
                isSame ? PlannedElementStatus.Unchanged : PlannedElementStatus.WillUpdate,
                false,
                Array.Empty<long>());
        }

        string plannedValue = template.Format(element.TemplateLevelName, counter);
        assignedInPlan.Add(plannedValue);
        counter++;

        if (outsideOccupied.TryGetValue(plannedValue, out var conflictIds))
        {
            if (conflictMode == ConflictResolutionMode.SkipConflictingElements)
            {
                return new PlannedElementNumber(
                    element,
                    plannedValue,
                    PlannedElementStatus.ConflictSkipped,
                    true,
                    conflictIds,
                    $"Конфликт с элементом вне охвата (ID: {string.Join(", ", conflictIds)}) — будет пропущен");
            }

            return new PlannedElementNumber(
                element,
                plannedValue,
                PlannedElementStatus.ConflictAllowed,
                true,
                conflictIds,
                $"Конфликт с элементом вне охвата (ID: {string.Join(", ", conflictIds)}) — запись с дубликатом");
        }

        bool unchanged = string.Equals(element.CurrentValue, plannedValue, StringComparison.Ordinal);
        return new PlannedElementNumber(
            element,
            plannedValue,
            unchanged ? PlannedElementStatus.Unchanged : PlannedElementStatus.WillUpdate,
            false,
            Array.Empty<long>());
    }

    private static List<LevelGroup> GroupAndOrderLevels(IReadOnlyList<ElementSnapshot> scopedElements)
    {
        var map = new Dictionary<LevelGroupKey, LevelGroup>();

        for (int i = 0; i < scopedElements.Count; i++)
        {
            var element = scopedElements[i];
            var key = new LevelGroupKey(
                element.HasLevel,
                element.LevelId,
                element.DisplayLevelName);

            if (!map.TryGetValue(key, out var group))
            {
                group = new LevelGroup(
                    element.HasLevel,
                    element.LevelElevationMm,
                    element.DisplayLevelName,
                    new List<ElementSnapshot>());
                map[key] = group;
            }

            group.Elements.Add(element);
        }

        var groups = new List<LevelGroup>(map.Values);
        groups.Sort((a, b) =>
        {
            int cmp = b.HasLevel.CompareTo(a.HasLevel);
            if (cmp != 0)
            {
                return cmp;
            }

            double elevA = a.ElevationMm ?? double.MaxValue;
            double elevB = b.ElevationMm ?? double.MaxValue;
            cmp = elevA.CompareTo(elevB);
            if (cmp != 0)
            {
                return cmp;
            }

            return StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
        });

        return groups;
    }

    private readonly record struct LevelGroupKey(bool HasLevel, long? LevelId, string DisplayName);

    private sealed record LevelGroup(
        bool HasLevel,
        double? ElevationMm,
        string DisplayName,
        List<ElementSnapshot> Elements);
}
