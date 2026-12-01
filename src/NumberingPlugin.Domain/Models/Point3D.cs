namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Точка в трехмерном пространстве (координаты в миллиметрах).
/// </summary>
public readonly record struct Point3D(double X, double Y, double Z);
