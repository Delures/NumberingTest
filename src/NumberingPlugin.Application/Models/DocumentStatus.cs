namespace NumberingPlugin.Application.Models;

/// <summary>
/// Состояние активного документа CAD-приложения — определяет, доступно ли действие в UI.
/// </summary>
/// <param name="HasActiveDocument">true, если в приложении открыт хотя бы один документ.</param>
/// <param name="IsSupported">true, если активный документ пригоден для нумерации.</param>
/// <param name="UnsupportedReason">Текст причины неподдержки (для предупреждения в UI); null, если документ поддерживается.</param>
/// <param name="Document">Идентификация активного документа; null, если документа нет.</param>
public sealed record DocumentStatus(
    bool HasActiveDocument,
    bool IsSupported,
    string? UnsupportedReason,
    DocumentIdentity? Document);