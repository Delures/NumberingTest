using NumberingPlugin.Application.Services;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.ViewModels;

/// <summary>
/// Отслеживает кеш элементов текущей категории, сырое выделение Revit, его пересечение
/// с категорией и формирует текстовое описание текущего охвата нумерации.
/// </summary>
public sealed class SelectionScopeTracker
{
    private IReadOnlyList<ElementSnapshot> _allElements = Array.Empty<ElementSnapshot>();
    private HashSet<long> _allElementIds = new();
    private HashSet<long> _rawModelSelectionIds = new();
    private List<long> _selectedInCategoryIds = new();

    /// <summary>Все элементы текущей категории в модели.</summary>
    public IReadOnlyList<ElementSnapshot> AllElements => _allElements;

    /// <summary>Идентификаторы выделенных в модели элементов, относящихся к текущей категории.</summary>
    public IReadOnlyList<long> SelectedInCategoryIds => _selectedInCategoryIds;

    /// <summary>Общее число элементов категории в модели.</summary>
    public int TotalCategoryCount => _allElements.Count;

    /// <summary>true — в текущем выделении Revit присутствуют элементы выбранной категории.</summary>
    public bool HasSelectedInModel => _selectedInCategoryIds.Count > 0;

    /// <summary>Сохраняет загруженные снапшоты категории и сырое выделение Revit, пересчитывая пересечение.</summary>
    public void SetCategoryData(IReadOnlyList<ElementSnapshot> elements, IReadOnlyCollection<long> rawSelectionIds)
    {
        _allElements = elements;
        _allElementIds = new HashSet<long>(elements.Count);
        for (int i = 0; i < elements.Count; i++)
        {
            _allElementIds.Add(elements[i].Id);
        }

        _rawModelSelectionIds = new HashSet<long>(rawSelectionIds);
        RefreshIntersection();
    }

    /// <summary>Обновляет сырое выделение Revit и возвращает true, если среди выделенных есть элементы текущей категории.</summary>
    public bool UpdateRawSelection(IReadOnlyCollection<long> rawSelectionIds)
    {
        _rawModelSelectionIds = new HashSet<long>(rawSelectionIds);
        RefreshIntersection();
        return HasSelectedInModel;
    }

    /// <summary>Полностью очищает кешированные элементы и пересечение выделения.</summary>
    public void Clear()
    {
        _allElements = Array.Empty<ElementSnapshot>();
        _allElementIds = new HashSet<long>();
        _selectedInCategoryIds = new List<long>();
    }

    /// <summary>Формирует человекочитаемое описание охвата плана для шапки таблицы.</summary>
    public string FormatScopeDescription(PlanComputationResult computation, bool showAllOverride)
    {
        if (computation.IsSelectionScopeActive)
        {
            return $"Охват: выбрано в модели ({computation.BaseScopeCount} из {_allElements.Count})";
        }

        if (HasSelectedInModel && showAllOverride)
        {
            return $"Охват: видимые в таблице ({computation.VisibleCount} из {_allElements.Count}, выделение сброшено)";
        }

        return $"Охват: видимые в таблице ({computation.VisibleCount} из {_allElements.Count})";
    }

    /// <summary>Пересекает сырое выделение Revit с Id текущей категории: на охват плана влияют только «свои» элементы.</summary>
    private void RefreshIntersection()
    {
        if (_rawModelSelectionIds.Count == 0 || _allElementIds.Count == 0)
        {
            _selectedInCategoryIds = new List<long>();
            return;
        }

        var list = new List<long>();
        foreach (long id in _rawModelSelectionIds)
        {
            if (_allElementIds.Contains(id))
            {
                list.Add(id);
            }
        }

        _selectedInCategoryIds = list;
    }
}
