using CommunityToolkit.Mvvm.ComponentModel;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.UI.Models;

/// <summary>
/// Строка таблицы элементов. Единственное неизменяемое поле — <see cref="ElementId"/> (идентичность).
/// Остальные поля обновляются на месте при пересчёте с тем же составом и порядком элементов —
/// тогда список не сбрасывается и не теряет прокрутку. Уведомления поднимаются только при реальных
/// изменениях (без PropertyChanged-шторма на 10 000+ строк).
/// </summary>
public sealed partial class ElementRowViewModel : ObservableObject
{
    private string _name;
    private string _levelName;
    private string _currentValue;
    private bool _hasPosition;
    private string _newValue;
    private PlannedElementStatus _status;
    private string? _note;

    public ElementRowViewModel(PlannedElementNumber planned)
    {
        ElementId = planned.Element.Id;
        _name = planned.Element.Name;
        _levelName = planned.Element.DisplayLevelName;
        _currentValue = planned.Element.CurrentValue;
        _hasPosition = planned.Element.HasPosition;
        _newValue = planned.PlannedValue;
        _status = planned.Status;
        _note = planned.Note;
    }

    /// <summary>Числовой Id элемента Revit (идентичность строки).</summary>
    public long ElementId { get; }

    /// <summary>Отображаемое имя элемента.</summary>
    public string Name => _name;

    /// <summary>Имя уровня (из DisplayLevelName снапшота).</summary>
    public string LevelName => _levelName;

    /// <summary>Текущее значение параметра нумерации в модели.</summary>
    public string CurrentValue => _currentValue;

    /// <summary>true — у элемента есть координаты (иначе он отсортирован в конец уровня).</summary>
    public bool HasPosition => _hasPosition;

    /// <summary>Запланированное новое значение.</summary>
    public string NewValue => _newValue;

    /// <summary>Доменный статус планирования.</summary>
    public PlannedElementStatus Status => _status;

    /// <summary>true — планируемый номер конфликтует с уже занятым (для подсветки строки).</summary>
    public bool HasConflict => _status is PlannedElementStatus.ConflictSkipped or PlannedElementStatus.ConflictAllowed;

    /// <summary>true — значение будет записано и отличается от текущего.</summary>
    public bool IsChanged =>
        _status is PlannedElementStatus.WillUpdate or PlannedElementStatus.ConflictAllowed
        && !string.Equals(_currentValue, _newValue, StringComparison.Ordinal);

    /// <summary>true — элемент пропущен из-за конфликта или недоступности параметра.</summary>
    public bool IsSkipped => _status is PlannedElementStatus.ConflictSkipped or PlannedElementStatus.ReadOnlySkipped;

    /// <summary>Человекочитаемый статус для колонки таблицы; дополняется «• без координат» при отсутствии позиции.</summary>
    public string StatusText
    {
        get
        {
            string text = _status switch
            {
                PlannedElementStatus.WillUpdate => "Обновится",
                PlannedElementStatus.Unchanged => "Без изменений",
                PlannedElementStatus.ConflictSkipped => "Конфликт (пропуск)",
                PlannedElementStatus.ConflictAllowed => "Конфликт (дубликат)",
                PlannedElementStatus.ReadOnlySkipped => "Недоступен",
                _ => string.Empty
            };

            return !_hasPosition ? text + " • без координат" : text;
        }
    }

    /// <summary>Подсказка: примечание планировщика, иначе объяснение про отсутствие координат, иначе текст статуса.</summary>
    public string TooltipText => !string.IsNullOrWhiteSpace(_note)
        ? _note!
        : !_hasPosition
            ? "Элемент не имеет координат (например, неразмещенное помещение) и перенесен в конец уровня."
            : StatusText;

    /// <summary>
    /// Обновляет отображаемые поля по новому плану. Возвращает false (без уведомлений),
    /// если ничего не изменилось.
    /// </summary>
    public bool Update(PlannedElementNumber planned)
    {
        bool changed = false;

        if (!string.Equals(_name, planned.Element.Name, StringComparison.Ordinal))
        {
            _name = planned.Element.Name;
            OnPropertyChanged(nameof(Name));
            changed = true;
        }

        if (!string.Equals(_levelName, planned.Element.DisplayLevelName, StringComparison.Ordinal))
        {
            _levelName = planned.Element.DisplayLevelName;
            OnPropertyChanged(nameof(LevelName));
            changed = true;
        }

        if (!string.Equals(_currentValue, planned.Element.CurrentValue, StringComparison.Ordinal))
        {
            _currentValue = planned.Element.CurrentValue;
            OnPropertyChanged(nameof(CurrentValue));
            OnPropertyChanged(nameof(IsChanged));
            changed = true;
        }

        if (_hasPosition != planned.Element.HasPosition)
        {
            _hasPosition = planned.Element.HasPosition;
            OnPropertyChanged(nameof(HasPosition));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(TooltipText));
            changed = true;
        }

        if (!string.Equals(_newValue, planned.PlannedValue, StringComparison.Ordinal))
        {
            _newValue = planned.PlannedValue;
            OnPropertyChanged(nameof(NewValue));
            OnPropertyChanged(nameof(IsChanged));
            changed = true;
        }

        if (_status != planned.Status)
        {
            _status = planned.Status;
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(HasConflict));
            OnPropertyChanged(nameof(IsChanged));
            OnPropertyChanged(nameof(IsSkipped));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(TooltipText));
            changed = true;
        }

        if (!string.Equals(_note, planned.Note, StringComparison.Ordinal))
        {
            _note = planned.Note;
            OnPropertyChanged(nameof(TooltipText));
            changed = true;
        }

        return changed;
    }
}
