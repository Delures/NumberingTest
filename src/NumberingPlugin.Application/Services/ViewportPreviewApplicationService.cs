using System.Diagnostics;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;
using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Application.Services;

/// <summary>
/// Координирует построение 2D-сцены предпросмотра полос рядов и порядка нумерации
/// и ее публикацию в порт вьюпорта Revit с логированием производительности.
/// </summary>
public sealed class ViewportPreviewApplicationService
{
    private readonly IViewportPreviewBuilder _viewportPreviewBuilder;
    private readonly IViewportPreviewService _viewportPreviewService;
    private readonly IAppLogger _logger;

    /// <summary>Создает сервис предпросмотра с построителем сцены, портом вьюпорта и логгером.</summary>
    public ViewportPreviewApplicationService(
        IViewportPreviewBuilder viewportPreviewBuilder,
        IViewportPreviewService viewportPreviewService,
        IAppLogger logger)
    {
        _viewportPreviewBuilder = viewportPreviewBuilder;
        _viewportPreviewService = viewportPreviewService;
        _logger = logger;
    }

    /// <summary>
    /// Строит 2D-сцену предпросмотра сетки, маршрута нумерации и маркеров для текущего плана
    /// и фиксирует [PERF]-замер построения. Вычисления не зависят от Revit API и безопасны в фоновом потоке.
    /// </summary>
    public ViewportPreviewScene BuildPreview(NumberingPlan plan, double columnWidthMm, double rowHeightMm)
    {
        var sw = Stopwatch.StartNew();
        var scene = _viewportPreviewBuilder.Build(plan, columnWidthMm, rowHeightMm);
        sw.Stop();
        _logger.Performance(
            "BuildViewportPreview",
            sw.ElapsedMilliseconds,
            $"Layers={scene.Layers.Count}, Segments={scene.TotalSegments}, Simplified={scene.IsSimplified}");
        return scene;
    }

    /// <summary>Передает сцену предпросмотра в порт вьюпорта и запрашивает перерисовку видов.</summary>
    public Task UpdatePreviewAsync(
        DocumentIdentity document,
        ViewportPreviewScene scene,
        CancellationToken ct = default) =>
        _viewportPreviewService.UpdatePreviewAsync(document, scene, ct);

    /// <summary>Сбрасывает предпросмотр во вьюпорте (при отключении сетки, скрытии окна или закрытии документа).</summary>
    public Task ClearPreviewAsync(CancellationToken ct = default) =>
        _viewportPreviewService.ClearPreviewAsync(ct);
}
