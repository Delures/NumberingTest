namespace NumberingPlugin.Application.Models;

public sealed record DocumentStatus(
    bool HasActiveDocument,
    bool IsSupported,
    string? UnsupportedReason,
    DocumentIdentity? Document);