using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт источника событий CAD-приложения о документах и выделении.
/// События могут подниматься не из UI-потока — маршалинг в свой поток выполняет подписчик.
/// </summary>
public interface IDocumentEventsSource
{
    /// <summary>Активным стал другой документ (открыт новый, переключение между окнами).</summary>
    event EventHandler<DocumentStatus>? ActiveDocumentChanged;

    /// <summary>Документ закрывается — подписчик должен очистить привязанные к нему данные.</summary>
    event EventHandler<DocumentIdentity>? DocumentClosing;

    /// <summary>Модель документа изменилась (любая транзакция, undo/redo) — данные устарели.</summary>
    event EventHandler<DocumentIdentity>? DocumentChanged;

    /// <summary>Изменилось выделение в модели; передается набор Id выделенных элементов (пустой — выделение снято).</summary>
    event EventHandler<IReadOnlyCollection<long>>? SelectionChanged;
}
