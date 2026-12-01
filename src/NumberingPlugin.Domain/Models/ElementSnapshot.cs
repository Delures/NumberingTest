namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Легковесный неизменяемый снимок элемента модели для работы вне контекста Revit API.
/// </summary>
/// <param name="Id">Идентификатор элемента — числовое представление Revit ElementId (long, единообразно для всех версий API 2021–2025).</param>
/// <param name="Name">Отображаемое имя: для помещений — параметр ROOM_NAME, иначе Element.Name, при пустом значении — «Элемент #{Id}».</param>
/// <param name="LevelId">Id уровня размещения (из LevelId, параметров привязки к уровню или уровня хоста); null, если уровень не определен.</param>
/// <param name="LevelName">Имя уровня размещения; null, если уровень не определен.</param>
/// <param name="LevelElevationMm">Отметка уровня в миллиметрах (конвертирована из футов Revit); null, если уровень не определен.</param>
/// <param name="CurrentValue">Текущее значение целевого параметра нумерации (Mark/Номер); пустая строка — значение не задано.</param>
/// <param name="Position">Расчетная точка элемента в миллиметрах (для стен — левый верхний угол); null, если координаты получить не удалось.</param>
/// <param name="IsParameterReadOnly">true, если целевой параметр нельзя записать (элемент в группе, чужая рабочая таблица worksharing и т.п.).</param>
/// <param name="ReadOnlyReason">Понятное пользователю пояснение недоступности записи; null, если параметр записываемый.</param>
/// <param name="VisualCenter">Визуальный центр элемента в миллиметрах для отрисовки маркеров и маршрута во вьюпорте (для стен — середина кривой); null — совпадает с <paramref name="Position"/>.</param>
public sealed record ElementSnapshot(
    long Id,
    string Name,
    long? LevelId,
    string? LevelName,
    double? LevelElevationMm,
    string CurrentValue,
    Point3D? Position,
    bool IsParameterReadOnly,
    string? ReadOnlyReason = null,
    Point3D? VisualCenter = null)
{
    /// <summary>true, если у элемента есть координаты и он участвует в пространственной сортировке (иначе — в конец уровня).</summary>
    public bool HasPosition => Position.HasValue;

    /// <summary>Визуальный центр элемента в миллиметрах для маркеров и маршрута во вьюпорте (если не задан отдельно — совпадает с <see cref="Position"/>).</summary>
    public Point3D? EffectiveVisualCenter => VisualCenter ?? Position;

    /// <summary>true, если элемент привязан к уровню (по Id или по имени).</summary>
    public bool HasLevel => LevelId.HasValue || !string.IsNullOrWhiteSpace(LevelName);

    /// <summary>Имя уровня для отображения в UI; «(Без уровня)», если уровень не определен.</summary>
    public string DisplayLevelName =>
        string.IsNullOrWhiteSpace(LevelName) ? "(Без уровня)" : LevelName!;

    /// <summary>Имя уровня для подстановки в шаблон (токен {Уровень}); «БезУровня», если уровень не определен.</summary>
    public string TemplateLevelName =>
        string.IsNullOrWhiteSpace(LevelName) ? "БезУровня" : LevelName!;
}
