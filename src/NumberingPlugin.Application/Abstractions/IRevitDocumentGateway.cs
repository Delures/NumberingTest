using NumberingPlugin.Application.Models;

namespace NumberingPlugin.Application.Abstractions;

public interface IRevitDocumentGateway
{
    Task<DocumentStatus> GetDocumentStatusAsync(CancellationToken ct = default);
    Task<CategoryLoadResult> LoadCategoryAsync(string categoryKey, CancellationToken ct = default);
    Task<ApplyWithReloadResult> ApplyNumberingAsync(NumberingApplyRequest request, CancellationToken ct = default);
}
