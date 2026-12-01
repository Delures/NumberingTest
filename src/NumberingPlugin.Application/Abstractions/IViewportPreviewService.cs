using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт отображения предпросмотра полос рядов и порядка нумерации во вьюпорте Revit.
/// </summary>
public interface IViewportPreviewService
{
    Task UpdatePreviewAsync(DocumentIdentity document, ViewportPreviewScene scene, CancellationToken ct = default);
    Task ClearPreviewAsync(CancellationToken ct = default);
}
