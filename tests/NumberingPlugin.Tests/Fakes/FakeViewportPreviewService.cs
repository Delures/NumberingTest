using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Tests.Fakes;

internal sealed class FakeViewportPreviewService : IViewportPreviewService
{
    public int UpdateCalls { get; private set; }
    public int ClearCalls { get; private set; }
    public DocumentIdentity? LastDocument { get; private set; }
    public ViewportPreviewScene? LastScene { get; private set; }

    public Task UpdatePreviewAsync(DocumentIdentity document, ViewportPreviewScene scene, CancellationToken ct = default)
    {
        UpdateCalls++;
        LastDocument = document;
        LastScene = scene;
        return Task.CompletedTask;
    }

    public Task ClearPreviewAsync(CancellationToken ct = default)
    {
        ClearCalls++;
        LastScene = null;
        return Task.CompletedTask;
    }
}
