using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

/// <summary>
/// Результат применения нумерации вместе с перечитанной категорией —
/// чтобы UI мог сразу показать актуальные значения без отдельного запроса.
/// </summary>
/// <param name="ApplyResult">Итог транзакции записи.</param>
/// <param name="ReloadedCategory">Свежие данные категории после записи; null, если перечитывание невозможно (прервано, документ потерян).</param>
public sealed record ApplyWithReloadResult(
    ApplyResult ApplyResult,
    CategoryLoadResult? ReloadedCategory);