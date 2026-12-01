using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace NumberingPlugin.UI.Controls;

/// <summary>
/// Коллекция для WPF DataGrid с пакетной заменой элементов за одно уведомление Reset,
/// что исключает тормоза UI при обновлении 10 000+ строк.
/// </summary>
public sealed class RangeObservableCollection<T> : ObservableCollection<T>
{
    private bool _suppressNotifications;

    /// <summary>
    /// Заменяет все содержимое за один проход: во время заполнения уведомления подавляются,
    /// затем поднимается единственный Reset — DataGrid перерисовывается однократно.
    /// </summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        _suppressNotifications = true;
        try
        {
            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }
        }
        finally
        {
            _suppressNotifications = false;
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Пропускает уведомление CollectionChanged, пока идет пакетное заполнение.</summary>
    protected override void OnCollectionChanged(NotifyCollectionChangedEventArgs e)
    {
        if (!_suppressNotifications)
        {
            base.OnCollectionChanged(e);
        }
    }

    /// <summary>Пропускает уведомление PropertyChanged, пока идет пакетное заполнение.</summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        if (!_suppressNotifications)
        {
            base.OnPropertyChanged(e);
        }
    }
}
