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

    /// <summary>
    /// Выполняет ту же пространственную кластеризацию, но возвращает структурированные полосы рядов
    /// с их вертикальными границами (<c>AnchorYMm</c> и <c>BandBottomYMm</c>) для визуализации сетки.
    /// </summary>
    /// <param name="elements">Снимки элементов одного уровня.</param>
    /// <param name="rowToleranceMm">Допуск в миллиметрах, задающий высоту полосы ряда.</param>
    /// <returns>Кластеризованные ряды сверху вниз и отдельный список неразмещенных элементов.</returns>
    SpatialLevelClustering ClusterWithinLevel(
        IReadOnlyList<ElementSnapshot> elements,
        double rowToleranceMm);
}
