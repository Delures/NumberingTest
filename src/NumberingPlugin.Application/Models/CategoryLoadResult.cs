using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

/// <summary>
/// Результат чтения категории из документа: данные для построения таблицы и предпросмотра.
/// </summary>
/// <param name="DocumentStatus">Состояние документа на момент чтения.</param>
/// <param name="CategoryKey">Ключ прочитанной категории.</param>
/// <param name="AllElements">Снапшоты всех элементов категории, прошедших фильтр реестра.</param>
/// <param name="SelectedElementIds">Id элементов, выделенных в модели на момент чтения (сырое выделение, без фильтра по категории — фильтрует ViewModel).</param>
/// <param name="LoadElapsedMs">Длительность чтения в миллисекундах ([PERF]).</param>
public sealed record CategoryLoadResult(
    DocumentStatus DocumentStatus,
    string CategoryKey,
    IReadOnlyList<ElementSnapshot> AllElements,
    IReadOnlyCollection<long> SelectedElementIds,
    long LoadElapsedMs);