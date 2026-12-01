using Autodesk.Revit.DB;

namespace NumberingPlugin.Revit.Categories;

/// <summary>
/// Полное определение категории нумерации — всё, что нужно Reader/Writer для работы
/// с одной категорией Revit. Добавление новой категории = одна запись в RevitCategoryRegistry.Definitions.
/// </summary>
/// <param name="Key">Стабильный ключ категории (используется в настройках и запросах), например «Walls».</param>
/// <param name="DisplayName">Отображаемое имя для UI, например «Стены».</param>
/// <param name="BuiltInCategory">Встроенная категория Revit для FilteredElementCollector.</param>
/// <param name="TargetParameter">Встроенный параметр, в который записывается номер (Mark, номер помещения).</param>
/// <param name="TargetParameterDisplayName">Отображаемое имя параметра — подставляется в сообщения о пропусках.</param>
/// <param name="DefaultTemplate">Шаблон нумерации по умолчанию, пока пользователь не сохранил свой.</param>
/// <param name="LocationStrategy">Стратегия извлечения позиции элемента для пространственной сортировки.</param>
/// <param name="ElementFilter">Дополнительный предикат после коллектора (например, только размещенные помещения); null — без фильтра.</param>
internal sealed record RevitCategoryDefinition(
    string Key,
    string DisplayName,
    BuiltInCategory BuiltInCategory,
    BuiltInParameter TargetParameter,
    string TargetParameterDisplayName,
    string DefaultTemplate,
    LocationExtractionStrategy LocationStrategy,
    Func<Element, bool>? ElementFilter = null);
