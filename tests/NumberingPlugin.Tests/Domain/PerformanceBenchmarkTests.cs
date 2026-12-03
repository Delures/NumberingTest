using System.Diagnostics;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;
using Xunit.Abstractions;

namespace NumberingPlugin.Tests.Domain;

public sealed class PerformanceBenchmarkTests
{
    private readonly ITestOutputHelper _output;

    public PerformanceBenchmarkTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void DomainPipeline_15000Elements_CompletesQuickly()
    {
        const int totalCount = 15_000;
        var elements = new List<ElementSnapshot>(totalCount);
        var rng = new Random(42);

        for (int i = 0; i < totalCount; i++)
        {
            int levelIdx = i % 10;
            elements.Add(new ElementSnapshot(
                Id: 100_000 + i,
                Name: $"Дверь ДГ-{i % 25:00}",
                LevelId: 1000 + levelIdx,
                LevelName: $"Этаж {levelIdx + 1:00}",
                LevelElevationMm: levelIdx * 3300.0,
                CurrentValue: i % 5 == 0 ? $"Д-Этаж {levelIdx + 1:00}-{(i % 200) + 1:000}" : string.Empty,
                Position: new Point3D(rng.NextDouble() * 100_000, rng.NextDouble() * 100_000, levelIdx * 3300.0),
                IsParameterReadOnly: false));
        }

        var parser = new NumberingTemplateParser();
        var template = parser.Parse("Д-{Уровень}-{N:3}").Template!;
        var planner = new NumberingPlanner(new SpatialGridSorter());

        // Warmup JIT
        _ = planner.BuildPlan(elements.Take(200).ToList(), elements.Take(100).ToList(), template, ConflictResolutionMode.SkipConflictingElements);
        _ = ElementSearchFilter.Filter(elements.Take(200).ToList(), "ДГ-05");

        var swSearch = Stopwatch.StartNew();
        var filtered = ElementSearchFilter.Filter(elements, "ДГ-05");
        swSearch.Stop();

        var swPlanAll = Stopwatch.StartNew();
        var planAll = planner.BuildPlan(elements, elements, template, ConflictResolutionMode.SkipConflictingElements, 1000.0, 500.0);
        swPlanAll.Stop();

        var swPlanSubset = Stopwatch.StartNew();
        var planSubset = planner.BuildPlan(elements, filtered, template, ConflictResolutionMode.SkipConflictingElements, 1000.0, 500.0);
        swPlanSubset.Stop();

        _output.WriteLine($"Search (15k -> {filtered.Count}): {swSearch.ElapsedMilliseconds} ms");
        _output.WriteLine($"Plan All (15k): {swPlanAll.ElapsedMilliseconds} ms");
        _output.WriteLine($"Plan Filtered + Outside Conflict Check ({filtered.Count} vs 15k): {swPlanSubset.ElapsedMilliseconds} ms");

        Assert.Equal(totalCount, planAll.Items.Count);
        Assert.True(planSubset.Items.Count > 0);
        Assert.True(swSearch.ElapsedMilliseconds < 250, $"Search too slow: {swSearch.ElapsedMilliseconds} ms");
        Assert.True(swPlanAll.ElapsedMilliseconds < 1000, $"PlanAll too slow: {swPlanAll.ElapsedMilliseconds} ms");
    }
}
