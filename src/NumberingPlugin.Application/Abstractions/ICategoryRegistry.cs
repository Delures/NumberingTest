using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт реестра категорий элементов, доступных для нумерации. Реализуется адаптером CAD-платформы.
/// </summary>
public interface ICategoryRegistry
{
    /// <summary>Все поддерживаемые категории в порядке отображения.</summary>
    IReadOnlyList<CategoryDescriptor> GetAll();

    /// <summary>Категория по ключу (сравнение без учета регистра).</summary>
    CategoryDescriptor GetByKey(string key);
}
