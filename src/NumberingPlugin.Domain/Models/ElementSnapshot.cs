namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Легковесный неизменяемый снимок элемента модели для работы вне контекста Revit API.
/// </summary>
public sealed record ElementSnapshot(
    long Id,
    string Name,
    long? LevelId,
    string? LevelName,
    double? LevelElevationMm,
    string CurrentValue,
    Point3D? Position,
    bool IsParameterReadOnly,
    string? ReadOnlyReason = null)
{
    public bool HasPosition => Position.HasValue;

    public bool HasLevel => LevelId.HasValue || !string.IsNullOrWhiteSpace(LevelName);

    public string DisplayLevelName =>
        string.IsNullOrWhiteSpace(LevelName) ? "(Без уровня)" : LevelName!;

    public string TemplateLevelName =>
        string.IsNullOrWhiteSpace(LevelName) ? "БезУровня" : LevelName!;
}
