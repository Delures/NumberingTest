using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Tests.Fakes;

internal sealed class FakeAppLogger : IAppLogger
{
    public List<string> Errors { get; } = new();
    public List<string> PerfLogs { get; } = new();

    public void Info(string message) { }
    public void Warning(string message) { }
    public void Error(string message, Exception? exception = null) => Errors.Add(message);
    public void Performance(string operationName, long elapsedMs, string? details = null) =>
        PerfLogs.Add($"{operationName}: {elapsedMs}ms ({details})");
}

internal sealed class FakeCategoryRegistry : ICategoryRegistry
{
    private static readonly IReadOnlyList<CategoryDescriptor> Categories = new[]
    {
        new CategoryDescriptor("Walls", "Стены", "Mark", "С-{Уровень}-{N:000}"),
        new CategoryDescriptor("Doors", "Двери", "Mark", "Д-{Уровень}-{N:000}"),
        new CategoryDescriptor("Windows", "Окна", "Mark", "ОК-{Уровень}-{N:000}"),
        new CategoryDescriptor("Rooms", "Помещения", "Номер", "{Уровень}.{N:00}")
    };

    public IReadOnlyList<CategoryDescriptor> GetAll() => Categories;

    public CategoryDescriptor GetByKey(string key) =>
        Categories.FirstOrDefault(c => c.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? Categories[0];
}

internal sealed class InMemorySettingsRepository : ISettingsRepository
{
    public PluginSettings Current { get; set; } = new();
    public int SaveCount { get; private set; }

    public PluginSettings Load() => Current.Clone();

    public void Save(PluginSettings settings)
    {
        Current = settings.Clone();
        SaveCount++;
    }
}

internal sealed class FakeRevitDocumentGateway : IRevitDocumentGateway
{
    public DocumentStatus Status { get; set; } = new(
        true,
        true,
        null,
        new DocumentIdentity("doc-1", "Project1.rvt", @"C:\Models\Project1.rvt"));

    public Dictionary<string, List<ElementSnapshot>> ElementsByCategory { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<long> SelectedIds { get; set; } = new();
    public NumberingApplyRequest? LastApplyRequest { get; private set; }
    public List<SkippedElementInfo> SimulatedApplySkips { get; } = new();
    public List<string> SimulatedWarnings { get; } = new();

    public Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default) =>
        Task.FromResult(Status);

    public Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default)
    {
        if (!Status.HasActiveDocument || !Status.IsSupported)
        {
            return Task.FromResult(new CategoryLoadResult(
                Status,
                categoryKey,
                Array.Empty<ElementSnapshot>(),
                Array.Empty<long>(),
                1));
        }

        var list = ElementsByCategory.TryGetValue(categoryKey, out var items)
            ? items.ToList()
            : new List<ElementSnapshot>();

        var selectedInCat = list.Where(e => SelectedIds.Contains(e.Id)).Select(e => e.Id).ToList();

        return Task.FromResult(new CategoryLoadResult(
            Status,
            categoryKey,
            list,
            selectedInCat,
            2));
    }

    public Task<ApplyWithReloadResult> ApplyNumberingAsync(NumberingApplyRequest request, CancellationToken ct = default)
    {
        LastApplyRequest = request;

        if (!Status.HasActiveDocument || !Status.IsSupported || Status.Document?.Key != request.ExpectedDocument.Key)
        {
            var aborted = new ApplyResult(
                false,
                "Активный документ изменился или был закрыт до записи.",
                0,
                0,
                Array.Empty<SkippedElementInfo>(),
                Array.Empty<string>(),
                1);
            return Task.FromResult(new ApplyWithReloadResult(aborted, null));
        }

        var list = ElementsByCategory.TryGetValue(request.CategoryKey, out var items)
            ? items
            : new List<ElementSnapshot>();

        var skipIds = SimulatedApplySkips.Select(s => s.ElementId).ToHashSet();
        int updated = 0;

        foreach (var write in request.Items)
        {
            if (skipIds.Contains(write.ElementId))
            {
                continue;
            }

            int idx = list.FindIndex(e => e.Id == write.ElementId);
            if (idx >= 0)
            {
                list[idx] = list[idx] with { CurrentValue = write.NewValue };
                updated++;
            }
        }

        var applyResult = new ApplyResult(
            true,
            null,
            updated,
            0,
            SimulatedApplySkips.ToList(),
            SimulatedWarnings.ToList(),
            3);

        var reloaded = LoadCategoryAsync(request.CategoryKey, ct).Result;
        return Task.FromResult(new ApplyWithReloadResult(applyResult, reloaded));
    }
}

internal sealed class FakeDocumentEventsSource : IDocumentEventsSource
{
    public event EventHandler<DocumentStatus>? ActiveDocumentChanged;
    public event EventHandler<DocumentIdentity>? DocumentClosing;
    public event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;

    public void RaiseActiveDocumentChanged(DocumentStatus status) => ActiveDocumentChanged?.Invoke(this, status);
    public void RaiseDocumentClosing(DocumentIdentity doc) => DocumentClosing?.Invoke(this, doc);
    public void RaiseSelectionChanged(IReadOnlyCollection<long> ids) => SelectionChanged?.Invoke(this, ids);
}
