using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Services;

/// <summary>
/// Результат расчета предпросмотра плана нумерации (вызывается на каждое изменение ввода в UI).
/// </summary>
/// <param name="TemplateValidation">Результат валидации шаблона — ошибки отображаются в UI.</param>
/// <param name="Plan">Рассчитанный план; при невалидном шаблоне — запасной план с пустыми значениями и статусом Unchanged (таблица продолжает показывать элементы).</param>
/// <param name="IsSelectionScopeActive">true, если охват = выделение в модели (есть выделенные элементы и не включен режим «показать все»).</param>
/// <param name="BaseScopeCount">Число элементов базового охвата (выделение или вся категория) до применения поиска.</param>
/// <param name="VisibleCount">Число элементов после применения поискового фильтра.</param>
/// <param name="ComputeElapsedMs">Длительность расчета в миллисекундах ([PERF]).</param>
public sealed record PlanComputationResult(
    TemplateValidationResult TemplateValidation,
    NumberingPlan Plan,
    bool IsSelectionScopeActive,
    int BaseScopeCount,
    int VisibleCount,
    long ComputeElapsedMs);