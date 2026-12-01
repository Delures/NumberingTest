using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт отображения предпросмотра полос рядов и порядка нумерации во вьюпорте CAD-платформы.
/// Позволяет слою приложения обновлять и очищать графику без зависимости от Revit DirectContext3D API.
/// </summary>
public interface IViewportPreviewService
{
    /// <summary>Передает новую сцену предпросмотра для указанного документа и инициирует перерисовку открытых видов.</summary>
    /// <param name="document">Идентификатор документа, к которому относится сцена (для фильтрации чужих открытых документов).</param>
    /// <param name="scene">Построенная сцена предпросмотра по уровням.</param>
    /// <param name="ct">Токен отмены операции.</param>
    Task UpdatePreviewAsync(DocumentIdentity document, ViewportPreviewScene scene, CancellationToken ct = default);

    /// <summary>Очищает текущую сцену предпросмотра и обновляет открытые виды.</summary>
    /// <param name="ct">Токен отмены операции.</param>
    Task ClearPreviewAsync(CancellationToken ct = default);
}
