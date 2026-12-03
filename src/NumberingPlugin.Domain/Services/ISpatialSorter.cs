using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Пространственная сортировка элементов внутри одного уровня по регулярной сетке.
/// </summary>
public interface ISpatialSorter
{
    /// <summary>
    /// Упорядочивает элементы в порядке обхода сетки: сверху вниз по рядам, слева направо по столбцам.
    /// Элементы без координат выносятся в конец и упорядочиваются по Id.
    /// </summary>
    /// <param name="elements">Снимки элементов одного уровня.</param>
    /// <param name="columnWidthMm">Ширина столбца сетки, мм.</param>
    /// <param name="rowHeightMm">Высота ряда сетки, мм.</param>
    /// <returns>Новый отсортированный список.</returns>
    IReadOnlyList<ElementSnapshot> SortWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double columnWidthMm,
        double rowHeightMm);

    /// <summary>
    /// Разбивает элементы уровня на регулярную сетку (ряды, столбцы и габариты) для визуализации предпросмотра.
    /// </summary>
    /// <param name="elements">Снимки элементов одного уровня.</param>
    /// <param name="columnWidthMm">Ширина столбца сетки, мм.</param>
    /// <param name="rowHeightMm">Высота ряда сетки, мм.</param>
    /// <returns>Структура сетки: непустые ряды сверху вниз, границы столбцов и неразмещенные элементы.</returns>
    SpatialGridLevel ClusterWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double columnWidthMm,
        double rowHeightMm);
}
