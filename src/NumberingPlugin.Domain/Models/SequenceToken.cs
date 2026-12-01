namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Токен порядкового номера: {N} или {N:000}. Значение счетчика сбрасывается на каждом уровне.
/// </summary>
/// <param name="PaddingWidth">Ширина дополнения нулями: {N} → 1 (без дополнения), {N:000} → 3 (001, 002, …). Допустимо от 1 до 9.</param>
public sealed record SequenceToken(int PaddingWidth) : TemplateToken;