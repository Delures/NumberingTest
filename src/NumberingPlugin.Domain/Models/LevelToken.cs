namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Токен подстановки имени уровня: {Уровень} или {Level} (регистронезависимо).
/// При рендеринге заменяется на имя уровня элемента, а для элементов без уровня — на «БезУровня».
/// </summary>
public sealed record LevelToken : TemplateToken;