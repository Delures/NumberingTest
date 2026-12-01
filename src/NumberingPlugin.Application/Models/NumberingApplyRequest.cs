namespace NumberingPlugin.Application.Models;

/// <summary>
/// Запрос на запись номеров в модель.
/// </summary>
/// <param name="ExpectedDocument">Документ, для которого рассчитан план; если активный документ уже другой — запись прерывается.</param>
/// <param name="CategoryKey">Ключ категории — по нему адаптер выбирает целевой параметр записи.</param>
/// <param name="Items">Элементы для записи (только те, у которых план требовал записи — ShouldWrite).</param>
public sealed record NumberingApplyRequest(
    DocumentIdentity ExpectedDocument,
    string CategoryKey,
    IReadOnlyList<ElementWriteItem> Items);