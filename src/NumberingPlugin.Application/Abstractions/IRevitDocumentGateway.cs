using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт работы с активным документом — единственный канал между слоем приложения и CAD-адаптером.
/// Все методы асинхронные: адаптер выполняет их в основном потоке Revit через ExternalEvent,
/// а вызывающая сторона (UI) просто ожидает Task.
/// </summary>
public interface IRevitDocumentGateway
{
    /// <summary>Проверяет состояние активного документа: есть ли он и поддерживается ли плагином.</summary>
    Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default);

    /// <summary>Читает из документа все элементы категории (со снапшотами) и текущее выделение в модели.</summary>
    Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default);

    /// <summary>Записывает номера в модель одной транзакцией и перечитывает категорию для актуального состояния UI.</summary>
    Task<ApplyWithReloadResult> ApplyNumberingAsync(
        NumberingApplyRequest request,
        CancellationToken ct = default,
        IProgress<NumberingProgress>? progress = null);
}
