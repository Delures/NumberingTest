namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Полная сцена предпросмотра полос рядов и порядка нумерации по уровням,
/// построенная с учетом бюджета сегментов.
/// </summary>
/// <param name="Layers">Слои 2D-геометрии по каждому уровню в порядке нумерации.</param>
/// <param name="TotalSegments">Суммарное количество 2D-отрезков во всех слоях сцены.</param>
/// <param name="MaxSegmentsBudget">Максимальный лимит сегментов, под который строилась сцена.</param>
/// <param name="IsSimplified">true, если из-за превышения лимита была применена прогрессивная деградация детализации.</param>
/// <param name="SimplificationNote">Пояснение уровня упрощения для отображения пользователю; null, если сцена построена полностью.</param>
public sealed record ViewportPreviewScene(
    IReadOnlyList<LevelPreviewLayer> Layers,
    int TotalSegments,
    int MaxSegmentsBudget,
    bool IsSimplified,
    string? SimplificationNote)
{
    /// <summary>Пустая сцена предпросмотра (используется для очистки или при отсутствии элементов с координатами).</summary>
    public static ViewportPreviewScene Empty { get; } = new(
        Array.Empty<LevelPreviewLayer>(),
        0,
        0,
        false,
        null);

    /// <summary>true, если в сцене нет слоев или ни одного отрезка для отрисовки.</summary>
    public bool IsEmpty => Layers.Count == 0 || TotalSegments == 0;
}
