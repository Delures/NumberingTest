namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Описание категории элементов для нумерации.
/// </summary>
public sealed record CategoryDescriptor(
    string Key,
    string DisplayName,
    string TargetParameterName,
    string DefaultTemplate);
