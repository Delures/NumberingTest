using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Управляет состоянием DirectContext3D-сервера и коалесцированной перерисовкой открытых видов Revit.
/// </summary>
internal sealed class RevitViewportPreviewService : IViewportPreviewService
{
    private readonly RevitGridPreviewServer _server;
    private readonly RevitExternalEventQueue _eventQueue;
    private readonly IAppLogger _logger;
    private int _redrawScheduled;

    public RevitViewportPreviewService(
        RevitGridPreviewServer server,
        RevitExternalEventQueue eventQueue,
        IAppLogger logger)
    {
        _server = server;
        _eventQueue = eventQueue;
        _logger = logger;
    }

    public Task UpdatePreviewAsync(DocumentIdentity document, ViewportPreviewScene scene, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        _server.SetScene(document.Key, scene);
        return RequestRedrawAsync(ct);
    }

    public Task ClearPreviewAsync(CancellationToken ct = default)
    {
        _server.Clear();
        return RequestRedrawAsync(ct);
    }

    private async Task RequestRedrawAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _redrawScheduled, 1) == 1)
        {
            return;
        }

        try
        {
            await _eventQueue.RunAsync(uiApp =>
            {
                Interlocked.Exchange(ref _redrawScheduled, 0);
                uiApp.ActiveUIDocument?.UpdateAllOpenViews();
                return true;
            }, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Exchange(ref _redrawScheduled, 0);
        }
        catch (InvalidOperationException)
        {
            // Очередь ExternalEvent могла быть остановлена при завершении Revit.
            Interlocked.Exchange(ref _redrawScheduled, 0);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _redrawScheduled, 0);
            _logger.Warning($"Не удалось обновить вьюпорт Revit для предпросмотра сетки: {ex.Message}");
        }
    }
}
