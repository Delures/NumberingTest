using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.Models;

public sealed record ConflictModeOption(
    ConflictResolutionMode Mode,
    string Title,
    string Description);

public sealed class ElementRowViewModel
{
    public long ElementId { get; }
    public string Name { get; }
    public string LevelName { get; }
    public string CurrentValue { get; }
    public string NewValue { get; }
    public PlannedElementStatus Status { get; }
    public string StatusText { get; }
    public string TooltipText { get; }
    public bool HasConflict { get; }
    public bool IsChanged { get; }
    public bool IsSkipped { get; }
    public bool HasPosition { get; }

    public ElementRowViewModel(PlannedElementNumber planned)
    {
        ElementId = planned.Element.Id;
        Name = planned.Element.Name;
        LevelName = planned.Element.DisplayLevelName;
        CurrentValue = planned.Element.CurrentValue;
        NewValue = planned.PlannedValue;
        Status = planned.Status;
        HasConflict = planned.HasConflict;
        HasPosition = planned.Element.HasPosition;

        IsChanged = planned.ShouldWrite && !string.Equals(CurrentValue, NewValue, StringComparison.Ordinal);
        IsSkipped = planned.Status is PlannedElementStatus.ConflictSkipped or PlannedElementStatus.ReadOnlySkipped;

        StatusText = planned.Status switch
        {
            PlannedElementStatus.WillUpdate => "Обновится",
            PlannedElementStatus.Unchanged => "Без изменений",
            PlannedElementStatus.ConflictSkipped => "Конфликт (пропуск)",
            PlannedElementStatus.ConflictAllowed => "Конфликт (дубликат)",
            PlannedElementStatus.AutoShifted => "Автосдвиг",
            PlannedElementStatus.ReadOnlySkipped => "Недоступен",
            _ => string.Empty
        };

        if (!HasPosition)
        {
            StatusText += " • без координат";
        }

        TooltipText = !string.IsNullOrWhiteSpace(planned.Note)
            ? planned.Note!
            : !HasPosition
                ? "Элемент не имеет координат (например, неразмещенное помещение) и перенесен в конец уровня."
                : StatusText;
    }
}
