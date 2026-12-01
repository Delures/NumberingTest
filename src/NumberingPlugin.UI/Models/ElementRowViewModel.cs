using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.Models;

/// <summary>
/// Неизменяемая строка таблицы элементов: адаптер от доменного PlannedElementNumber
/// к отображаемым свойствам (текст статуса, tooltip, флаги для подсветки).
/// Строки пересоздаются на каждый пересчет плана и пакетно заменяются
/// в RangeObservableCollection — построчных уведомлений нет.
/// </summary>
public sealed class ElementRowViewModel
{
    /// <summary>Числовой Id элемента Revit.</summary>
    public long ElementId { get; }

    /// <summary>Отображаемое имя элемента.</summary>
    public string Name { get; }

    /// <summary>Имя уровня (из DisplayLevelName снапшота).</summary>
    public string LevelName { get; }

    /// <summary>Текущее значение параметра нумерации в модели.</summary>
    public string CurrentValue { get; }

    /// <summary>Запланированное новое значение.</summary>
    public string NewValue { get; }

    /// <summary>Доменный статус планирования.</summary>
    public PlannedElementStatus Status { get; }

    /// <summary>Человекочитаемый статус для колонки таблицы; дополняется «• без координат» при отсутствии позиции.</summary>
    public string StatusText { get; }

    /// <summary>Подсказка: примечание планировщика, иначе объяснение про отсутствие координат, иначе текст статуса.</summary>
    public string TooltipText { get; }

    /// <summary>true — планируемый номер конфликтует с уже занятым (для подсветки строки).</summary>
    public bool HasConflict { get; }

    /// <summary>true — значение будет записано (ShouldWrite и отличается от текущего).</summary>
    public bool IsChanged { get; }

    /// <summary>true — элемент пропущен из-за конфликта или недоступности параметра.</summary>
    public bool IsSkipped { get; }

    /// <summary>true — у элемента есть координаты (иначе он отсортирован в конец уровня).</summary>
    public bool HasPosition { get; }

    /// <summary>Раскрывает PlannedElementNumber в отображаемые свойства строки.</summary>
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
