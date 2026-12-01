using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using NumberingPlugin.Application.Abstractions;
using NumberingPlugin.Application.Models;
using NumberingPlugin.Revit.Compatibility;

namespace NumberingPlugin.Revit.Services;

/// <summary>
/// Транслирует события Revit (переключение вида/документа, закрытие, изменение выделения)
/// в независимый от Revit API интерфейс IDocumentEventsSource.
/// </summary>
internal sealed class RevitDocumentEventsBridge : IDocumentEventsSource
{
    private readonly RevitDocumentReader _reader;
    private readonly IAppLogger _logger;
    private UIControlledApplication? _uiControlledApp;

    public event EventHandler<DocumentStatus>? ActiveDocumentChanged;
    public event EventHandler<DocumentIdentity>? DocumentClosing;
#if !REVIT2023_OR_GREATER
#pragma warning disable CS0067
#endif
    public event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;
#if !REVIT2023_OR_GREATER
#pragma warning restore CS0067
#endif

    public RevitDocumentEventsBridge(RevitDocumentReader reader, IAppLogger logger)
    {
        _reader = reader;
        _logger = logger;
    }

    public void Attach(UIControlledApplication application)
    {
        _uiControlledApp = application;
        application.ViewActivated += OnViewActivated;
        application.ControlledApplication.DocumentClosing += OnDocumentClosing;
        application.ControlledApplication.DocumentClosed += OnDocumentClosed;
#if REVIT2023_OR_GREATER
        application.SelectionChanged += OnSelectionChanged;
#endif
    }

    public void Detach()
    {
        if (_uiControlledApp is null)
        {
            return;
        }

        _uiControlledApp.ViewActivated -= OnViewActivated;
        _uiControlledApp.ControlledApplication.DocumentClosing -= OnDocumentClosing;
        _uiControlledApp.ControlledApplication.DocumentClosed -= OnDocumentClosed;
#if REVIT2023_OR_GREATER
        _uiControlledApp.SelectionChanged -= OnSelectionChanged;
#endif
        _uiControlledApp = null;
    }

    private void OnViewActivated(object? sender, ViewActivatedEventArgs e)
    {
        try
        {
            Document? doc = e.CurrentActiveView?.Document ?? e.Document;
            DocumentStatus status = _reader.GetDocumentStatus(doc);
            ActiveDocumentChanged?.Invoke(this, status);
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка обработки ViewActivated.", ex);
        }
    }

    private void OnDocumentClosing(object? sender, DocumentClosingEventArgs e)
    {
        try
        {
            Document doc = e.Document;
            var identity = new DocumentIdentity(doc.GetDocumentKey(), doc.Title, doc.PathName ?? string.Empty);
            DocumentClosing?.Invoke(this, identity);
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка обработки DocumentClosing.", ex);
        }
    }

    private void OnDocumentClosed(object? sender, DocumentClosedEventArgs e)
    {
        try
        {
            if (sender is Autodesk.Revit.ApplicationServices.Application revitApp && revitApp.Documents.Size == 0)
            {
                ActiveDocumentChanged?.Invoke(this, _reader.GetDocumentStatus((Document?)null));
            }
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка обработки DocumentClosed.", ex);
        }
    }

#if REVIT2023_OR_GREATER
    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        try
        {
            ICollection<ElementId> ids = e.GetSelectedElements();
            var list = new List<long>(ids.Count);
            foreach (ElementId id in ids)
            {
                list.Add(id.GetIdValue());
            }

            SelectionChanged?.Invoke(this, list);
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка обработки SelectionChanged.", ex);
        }
    }
#endif
}
