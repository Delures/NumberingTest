using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Models;

public sealed class PluginSettings
{
    public string LastCategoryKey { get; set; } = "Doors";
    public ConflictResolutionMode ConflictResolutionMode { get; set; } = ConflictResolutionMode.SkipConflictingElements;
    public double RowToleranceMm { get; set; } = 500.0;
    public int StartNumber { get; set; } = 1;
    public Dictionary<string, CategorySettings> Categories { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public PluginSettings Clone()
    {
        var copy = new PluginSettings
        {
            LastCategoryKey = LastCategoryKey,
            ConflictResolutionMode = ConflictResolutionMode,
            RowToleranceMm = RowToleranceMm,
            StartNumber = StartNumber,
            Categories = new Dictionary<string, CategorySettings>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var pair in Categories)
        {
            copy.Categories[pair.Key] = new CategorySettings
            {
                Template = pair.Value.Template
            };
        }

        return copy;
    }
}

public sealed class CategorySettings
{
    public string Template { get; set; } = string.Empty;
}
