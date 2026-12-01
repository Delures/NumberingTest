using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Построитель 2D-геометрии предпросмотра полос рядов и порядка нумерации по уровням.
/// </summary>
public interface IViewportPreviewBuilder
{
    /// <summary>
    /// Строит сцену предпросмотра для заданного плана нумерации с ограничением на общее число отрезков.
    /// </summary>
    /// <param name="plan">Рассчитанный план нумерации (элементы берутся в порядке уровней, отбираются только имеющие координаты).</param>
    /// <param name="rowToleranceMm">Допуск полосы ряда в миллиметрах, определяющий высоту прямоугольников рядов.</param>
    /// <param name="maxTotalSegments">Бюджет отрезков (по умолчанию <see cref="ViewportPreviewBuilder.DefaultMaxTotalSegments"/>).</param>
    /// <returns>Сцена предпросмотра по уровням или <see cref="ViewportPreviewScene.Empty"/> при отсутствии позиционированных элементов.</returns>
    ViewportPreviewScene Build(
        NumberingPlan plan,
        double rowToleranceMm,
        int maxTotalSegments = ViewportPreviewBuilder.DefaultMaxTotalSegments);
}
