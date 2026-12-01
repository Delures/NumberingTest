using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.Models;

/// <summary>
/// Элемент списка выбора режима разрешения конфликтов нумерации.
/// </summary>
/// <param name="Mode">Доменное значение режима, передаваемое в планировщик.</param>
/// <param name="Title">Краткое название для UI.</param>
/// <param name="Description">Развернутое пояснение поведения режима.</param>
public sealed record ConflictModeOption(
    ConflictResolutionMode Mode,
    string Title,
    string Description);