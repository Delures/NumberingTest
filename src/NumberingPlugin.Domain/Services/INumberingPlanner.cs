using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Строит план нумерации для текущего охвата элементов.
/// </summary>
public interface INumberingPlanner
{
    /// <summary>
    /// Назначает номера элементам охвата: группирует их по уровням (сначала имеющие уровень — по возрастанию отметки,
    /// затем без уровня), внутри каждого уровня сортирует <see cref="ISpatialSorter"/>, рендерит значения по шаблону
    /// и сверяет их с номерами, уже занятыми элементами той же категории вне охвата (без учета регистра).
    /// Счетчик сбрасывается на <paramref name="startNumber"/> для каждого уровня; элементы только для чтения тоже расходуют слот номера.
    /// </summary>
    /// <param name="allCategoryElements">Все элементы категории в документе — источник «занятых» номеров вне охвата.</param>
    /// <param name="scopedElements">Элементы текущего охвата (выделенные в модели или все элементы категории).</param>
    /// <param name="template">Разобранный шаблон нумерации.</param>
    /// <param name="conflictMode">Стратегия разрешения конфликтов: пропуск или разрешение дубликатов.</param>
    /// <param name="columnWidthMm">Ширина столбца сетки сортировки, мм (по умолчанию 1000).</param>
    /// <param name="rowHeightMm">Высота ряда сетки сортировки, мм (по умолчанию 500).</param>
    /// <param name="startNumber">Стартовое значение счетчика на каждом уровне; значения меньше 1 приводят к 1.</param>
    /// <returns>План со всеми элементами охвата в порядке нумерации и сводными счетчиками.</returns>
    NumberingPlan BuildPlan(
        IReadOnlyList<ElementSnapshot> allCategoryElements,
        IReadOnlyList<ElementSnapshot> scopedElements,
        NumberingTemplate template,
        ConflictResolutionMode conflictMode,
        double columnWidthMm = 1000.0,
        double rowHeightMm = 500.0,
        int startNumber = 1);
}
