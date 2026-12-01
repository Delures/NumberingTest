using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Abstractions;

public interface IDocumentEventsSource
{
    event EventHandler<DocumentStatus>? ActiveDocumentChanged;
    event EventHandler<DocumentIdentity>? DocumentClosing;
    event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;
}
