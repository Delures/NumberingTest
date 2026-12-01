namespace NumberingPlugin.Domain.Models;

public sealed record TemplateValidationResult(
    bool IsValid,
    NumberingTemplate? Template,
    IReadOnlyList<string> Errors);