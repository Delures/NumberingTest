namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Токен порядкового номера: {N} или {N:3}. Значение счетчика сбрасывается на каждом уровне.
/// </summary>
/// <param name="PaddingWidth">Ширина дополнения нулями: {N} → null (без дополнения), {N:3} → 3 (001, 002, …). Допустимо от 1.</param>
public sealed record SequenceToken(int? PaddingWidth) : TemplateToken;
