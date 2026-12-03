using NumberingPlugin.Application;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Реализация <see cref="IRevitDocumentGateway"/> — фасад над Reader/Writer.
/// Каждый метод передает делегат в <see cref="RevitExternalEventQueue.RunAsync{T}(Func{UIApplication, T}, CancellationToken)"/>,
/// который исполняет его в основном потоке Revit и возвращает Task: UI-поток асинхронно ждет результат,
/// не нарушая правило «Revit API только из основного потока».
/// </summary>
internal sealed class RevitDocumentGateway : IRevitDocumentGateway
{
    private readonly RevitExternalEventQueue _eventQueue;
    private readonly RevitDocumentReader _reader;
    private readonly RevitDocumentWriter _writer;

    public RevitDocumentGateway(
        RevitExternalEventQueue eventQueue,
        RevitDocumentReader reader,
        RevitDocumentWriter writer)
    {
        _eventQueue = eventQueue;
        _reader = reader;
        _writer = writer;
    }

    /// <inheritdoc />
    public Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default) =>
        _eventQueue.RunAsync(uiApp => _reader.GetDocumentStatus(uiApp), ct);

    /// <inheritdoc />
    public Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default) =>
        _eventQueue.RunAsync(uiApp => _reader.ReadCategory(uiApp, categoryKey), ct);

    /// <inheritdoc />
    public Task<ApplyWithReloadResult> ApplyNumberingAsync(
        NumberingApplyRequest request,
        CancellationToken ct = default,
        IProgress<NumberingProgress>? progress = null) =>
        _eventQueue.RunAsync(uiApp => _writer.Apply(uiApp, request, progress), ct);
}
