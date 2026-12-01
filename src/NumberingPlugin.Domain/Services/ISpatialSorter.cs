using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Пространственная сортировка элементов внутри одного уровня.
/// </summary>
public interface ISpatialSorter
{
    /// <summary>
    /// Упорядочивает элементы в порядке «чтения чертежа»: кластеризует их на полосы рядов по Y с заданным допуском,
    /// полосы сортирует сверху вниз, элементы внутри полосы — слева направо.
    /// Элементы без координат выносятся в конец и упорядочиваются по Id.
    /// </summary>
    /// <param name="elements">Снимки элементов одного уровня.</param>
    /// <param name="rowToleranceMm">Допуск в миллиметрах, в пределах которого элементы по Y считаются одной полосой ряда.</param>
    /// <returns>Новый отсортированный список (исходный не изменяется).</returns>
    IReadOnlyList<ElementSnapshot> SortWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm);

    SpatialLevelClustering ClusterWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm);
}
