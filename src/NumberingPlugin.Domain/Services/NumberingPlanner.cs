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

    /// <inheritdoc/>
    public NumberingPlan BuildPlan(
        IReadOnlyList<ElementSnapshot> allCategoryElements,
        IReadOnlyList<ElementSnapshot> scopedElements,
        NumberingTemplate template,
        ConflictResolutionMode conflictMode,
        double columnWidthMm = 1000.0,
        double rowHeightMm = 500.0,
        int startNumber = 1)
    {
        if (scopedElements.Count == 0)
        {
            return new NumberingPlan(Array.Empty<PlannedElementNumber>(), 0, 0, 0, 0);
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

        // Значения ReadOnly-элементов внутри охвата тоже неприкосновенны: их нельзя перезаписать,
        // поэтому если соседнему элементу назначить тот же номер — в модель уедет дубликат.
        for (int i = 0; i < scopedElements.Count; i++)
        {
            var elem = scopedElements[i];
            if (!elem.IsParameterReadOnly || string.IsNullOrWhiteSpace(elem.CurrentValue))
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

        int toWriteCount = 0;
        int unchangedCount = 0;
        int conflictCount = 0;
        int skippedCount = 0;
        int initialCounter = Math.Max(1, startNumber);

        for (int g = 0; g < levelGroups.Count; g++)
        {
            var group = levelGroups[g];
            var sortedElements = _spatialSorter.SortWithinLevel(group.Elements, columnWidthMm, rowHeightMm);
            int counter = initialCounter;

            for (int i = 0; i < sortedElements.Count; i++)
            {
                var element = sortedElements[i];
                var planned = PlanSingleElement(
                    element,
                    template,
                    conflictMode,
                    outsideOccupied,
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
            skippedCount);
    }

    /// <summary>
    /// Планирует номер одного элемента: рендерит значение по шаблону и инкрементирует счетчик
    /// (слот расходуется даже для элементов только для чтения), затем разбирает конфликт с номерами вне охвата
    /// согласно выбранному режиму. Сравнение конфликтов — без учета регистра, «не изменилось» — с учетом (Ordinal).
    /// </summary>
    private static PlannedElementNumber PlanSingleElement(
        ElementSnapshot element,
        NumberingTemplate template,
        ConflictResolutionMode conflictMode,
        Dictionary<string, List<long>> outsideOccupied,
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

        string plannedValue = template.Format(element.TemplateLevelName, counter);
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

    /// <summary>
    /// Группирует элементы по уровням и задает порядок обхода групп:
    /// сначала имеющие уровень (по возрастанию отметки), затем без уровня; при равной отметке — по имени (OrdinalIgnoreCase).
    /// </summary>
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

    /// <summary>Ключ группировки: элементы одного уровня имеют одинаковую тройку (наличие уровня, Id уровня, отображаемое имя).</summary>
    private readonly record struct LevelGroupKey(bool HasLevel, long? LevelId, string DisplayName);

    /// <summary>Группа элементов одного уровня с отметкой для упорядочивания обхода.</summary>
    private sealed record LevelGroup(
        bool HasLevel,
        double? ElevationMm,
        string DisplayName,
        List<ElementSnapshot> Elements);
}
