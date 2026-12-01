using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Abstractions;

public interface ICategoryRegistry
{
    IReadOnlyList<CategoryDescriptor> GetAll();
    CategoryDescriptor GetByKey(string key);
}
