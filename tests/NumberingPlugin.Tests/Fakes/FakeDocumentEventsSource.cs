using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Tests.Fakes;

internal sealed class FakeDocumentEventsSource : IDocumentEventsSource
{
    public event EventHandler<DocumentStatus>? ActiveDocumentChanged;
    public event EventHandler<DocumentIdentity>? DocumentClosing;
    public event EventHandler<DocumentIdentity>? DocumentChanged;
    public event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;

    public void RaiseActiveDocumentChanged(DocumentStatus status) => ActiveDocumentChanged?.Invoke(this, status);
    public void RaiseDocumentClosing(DocumentIdentity doc) => DocumentClosing?.Invoke(this, doc);
    public void RaiseDocumentChanged(DocumentIdentity doc) => DocumentChanged?.Invoke(this, doc);
    public void RaiseSelectionChanged(IReadOnlyCollection<long> ids) => SelectionChanged?.Invoke(this, ids);
}