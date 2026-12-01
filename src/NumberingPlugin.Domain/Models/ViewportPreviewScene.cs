namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Полная сцена предпросмотра полос рядов и порядка нумерации по уровням.
/// </summary>
public sealed record ViewportPreviewScene(
    IReadOnlyList<LevelPreviewLayer> Layers,
    int TotalSegments,
    int MaxSegmentsBudget,
    bool IsSimplified,
    string? SimplificationNote)
{
    public static ViewportPreviewScene Empty { get; } = new(
        Array.Empty<LevelPreviewLayer>(),
        0,
        0,
        false,
        null);

    public bool IsEmpty => Layers.Count == 0 || TotalSegments == 0;
}
