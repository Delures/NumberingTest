using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Построитель 2D-геометрии предпросмотра полос рядов и порядка нумерации по уровням.
/// </summary>
public interface IViewportPreviewBuilder
{
    ViewportPreviewScene Build(
        NumberingPlan plan,
        double rowToleranceMm,
        int maxTotalSegments = ViewportPreviewBuilder.DefaultMaxTotalSegments);
}
