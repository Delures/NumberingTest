using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class ElementSearchFilterTests
{
    [Fact]
    public void Filter_MatchesCaseInsensitiveSubstringAcrossAllSearchableColumns()
    {
        var items = new[]
        {
            new ElementSnapshot(10025, "Дверь ДГ 21-9", 1, "Этаж 01", 0, "Д-01-001", null, false),
            new ElementSnapshot(10026, "Окно ОП 15-12", 2, "Этаж 02", 3000, "ОК-02-001", null, false),
            new ElementSnapshot(20001, "Стена Наружная 250", null, null, null, "С-001", null, false)
        };

        Assert.Single(ElementSearchFilter.Filter(items, "дг 21"));
        Assert.Single(ElementSearchFilter.Filter(items, "10026"));
        Assert.Single(ElementSearchFilter.Filter(items, "этаж 02"));
        Assert.Single(ElementSearchFilter.Filter(items, "с-001"));
        Assert.Single(ElementSearchFilter.Filter(items, "без уровня"));
        Assert.Equal(3, ElementSearchFilter.Filter(items, "   ").Count);
    }
}
