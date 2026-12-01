using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Адаптер <see cref="IViewportPreviewService"/>: обновляет состояние <see cref="RevitGridPreviewServer"/>
/// и планирует коалесцированную перерисовку открытых видов Revit через <see cref="RevitExternalEventQueue"/>.
/// </summary>
internal sealed class RevitViewportPreviewService : IViewportPreviewService
{
    private readonly RevitGridPreviewServer _server;
    private readonly RevitExternalEventQueue _eventQueue;
    private readonly IAppLogger _logger;
    private int _redrawScheduled;

    /// <summary>Создает сервис предпросмотра поверх DirectContext3D-сервера и очереди ExternalEvent.</summary>
    public RevitViewportPreviewService(
        RevitGridPreviewServer server,
        RevitExternalEventQueue eventQueue,
        IAppLogger logger)
    {
        _server = server;
        _eventQueue = eventQueue;
        _logger = logger;
    }

    /// <summary>Обновляет сцену предпросмотра для документа и инициирует перерисовку открытых видов.</summary>
    public Task UpdatePreviewAsync(DocumentIdentity document, ViewportPreviewScene scene, CancellationToken ct = default)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        _server.SetScene(document.Key, scene);
        return RequestRedrawAsync(ct);
    }

    /// <summary>Сбрасывает сцену предпросмотра и обновляет открытые виды для немедленного скрытия графики.</summary>
    public Task ClearPreviewAsync(CancellationToken ct = default)
    {
        _server.Clear();
        return RequestRedrawAsync(ct);
    }

    /// <summary>
    /// Коалесцирует частые запросы обновления (через <c>Interlocked.Exchange</c>), чтобы не ставить
    /// дублирующие вызовы <c>UpdateAllOpenViews()</c> в очередь <c>ExternalEvent</c>.
    /// </summary>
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
