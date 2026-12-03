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

    /// <inheritdoc />
    public event EventHandler<DocumentStatus>? ActiveDocumentChanged;

    /// <inheritdoc />
    public event EventHandler<DocumentIdentity>? DocumentClosing;

    /// <inheritdoc />
    public event EventHandler<DocumentIdentity>? DocumentChanged;

#if !REVIT2023_OR_GREATER
#pragma warning disable CS0067
#endif
    /// <inheritdoc />
    /// <remarks>Фактически поднимается только в Revit 2023+ (событие SelectionChanged появилось в API 2023).</remarks>
    public event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;
#if !REVIT2023_OR_GREATER
#pragma warning restore CS0067
#endif

    public RevitDocumentEventsBridge(RevitDocumentReader reader, IAppLogger logger)
    {
        _reader = reader;
        _logger = logger;
    }

    /// <summary>
    /// Подписывается на события Revit: ViewActivated (переключение видов/документов),
    /// DocumentClosing, DocumentClosed и SelectionChanged (только Revit 2023+).
    /// </summary>
    public void Attach(UIControlledApplication application)
    {
        _uiControlledApp = application;
        application.ViewActivated += OnViewActivated;
        application.ControlledApplication.DocumentClosing += OnDocumentClosing;
        application.ControlledApplication.DocumentClosed += OnDocumentClosed;
        application.ControlledApplication.DocumentChanged += OnDocumentChanged;
#if REVIT2023_OR_GREATER
        application.SelectionChanged += OnSelectionChanged;
#endif
    }

    /// <summary>Отписывается от всех событий Revit; вызывается при остановке плагина.</summary>
    public void Detach()
    {
        if (_uiControlledApp is null)
        {
            return;
        }

        _uiControlledApp.ViewActivated -= OnViewActivated;
        _uiControlledApp.ControlledApplication.DocumentClosing -= OnDocumentClosing;
        _uiControlledApp.ControlledApplication.DocumentClosed -= OnDocumentClosed;
        _uiControlledApp.ControlledApplication.DocumentChanged -= OnDocumentChanged;
#if REVIT2023_OR_GREATER
        _uiControlledApp.SelectionChanged -= OnSelectionChanged;
#endif
        _uiControlledApp = null;
    }

    /// <summary>Активирован вид (в т.ч. переключение между документами) — уведомляет о статусе нового активного документа. Ошибки логируются и не пробрасываются в Revit.</summary>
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

    /// <summary>Документ закрывается — передает его идентификацию, чтобы UI очистил привязанные данные.</summary>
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

    /// <summary>Документ закрыт — если открытых документов не осталось, уведомляет статусом «нет документа».</summary>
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

    /// <summary>Модель документа изменилась (транзакция, undo/redo) — уведомляет идентификацией документа.</summary>
    private void OnDocumentChanged(object? sender, DocumentChangedEventArgs e)
    {
        try
        {
            Document doc = e.GetDocument();
            if (doc is null)
            {
                return;
            }

            var identity = new DocumentIdentity(doc.GetDocumentKey(), doc.Title, doc.PathName ?? string.Empty);
            DocumentChanged?.Invoke(this, identity);
        }
        catch (Exception ex)
        {
            _logger.Error("Ошибка обработки DocumentChanged.", ex);
        }
    }

#if REVIT2023_OR_GREATER
    /// <summary>Revit 2023+: переводит выделенные ElementId в числовые Id и уведомляет подписчиков.</summary>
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
