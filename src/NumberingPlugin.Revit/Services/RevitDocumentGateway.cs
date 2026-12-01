using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Revit.Services;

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

    public Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default) =>
        _eventQueue.RunAsync(uiApp => _reader.GetDocumentStatus(uiApp), ct);

    public Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default) =>
        _eventQueue.RunAsync(uiApp => _reader.ReadCategory(uiApp, categoryKey), ct);

    public Task<ApplyWithReloadResult> ApplyNumberingAsync(NumberingApplyRequest request, CancellationToken ct = default) =>
        _eventQueue.RunAsync(uiApp => _writer.Apply(uiApp, request), ct);
}
