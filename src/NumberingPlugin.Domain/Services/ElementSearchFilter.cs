using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Поиск по таблице элементов без учета регистра по частичному совпадению.
/// </summary>
public static class ElementSearchFilter
{
    /// <summary>
    /// Оставляет элементы, у которых Id, имя, отображаемое имя уровня или текущее значение содержат подстроку запроса.
    /// </summary>
    /// <param name="elements">Исходный список элементов.</param>
    /// <param name="searchText">Строка поиска (пробелы по краям отбрасываются); null/пустая — возвращается исходный список.</param>
    /// <returns>Отфильтрованный список; сравнение без учета регистра.</returns>
    public static IReadOnlyList<ElementSnapshot> Filter(
        IReadOnlyList<ElementSnapshot> elements,
        string? searchText)
    {
        if (elements.Count == 0 || string.IsNullOrWhiteSpace(searchText))
        {
            return elements;
        }

        string query = searchText!.Trim();
        var filtered = new List<ElementSnapshot>();

        for (int i = 0; i < elements.Count; i++)
        {
            var item = elements[i];
            if (ContainsIgnoreCase(item.Id.ToString(), query)
                || ContainsIgnoreCase(item.Name, query)
                || ContainsIgnoreCase(item.DisplayLevelName, query)
                || ContainsIgnoreCase(item.CurrentValue, query))
            {
                filtered.Add(item);
            }
        }

        return filtered;
    }

    private static bool ContainsIgnoreCase(string? source, string query)
    {
        if (string.IsNullOrEmpty(source))
        {
            return false;
        }

        return source!.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
