using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Tests.Fakes;

internal sealed class FakeCategoryRegistry : ICategoryRegistry
{
    private static readonly IReadOnlyList<CategoryDescriptor> Categories = new[]
    {
        new CategoryDescriptor("Walls", "Стены", "Mark", "С-{Уровень}-{N:3}"),
        new CategoryDescriptor("Doors", "Двери", "Mark", "Д-{Уровень}-{N:3}"),
        new CategoryDescriptor("Windows", "Окна", "Mark", "ОК-{Уровень}-{N:3}"),
        new CategoryDescriptor("Rooms", "Помещения", "Номер", "{Уровень}.{N:2}")
    };

    public IReadOnlyList<CategoryDescriptor> GetAll() => Categories;

    public CategoryDescriptor GetByKey(string key) =>
        Categories.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Categories[0];
}