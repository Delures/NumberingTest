namespace NumberingPlugin.Application.Models;

/// <summary>
/// Идентификация документа — позволяет проверить «это все еще тот же документ»
/// между расчетом предпросмотра и записью (защита от переключения документов).
/// </summary>
/// <param name="Key">Уникальный ключ документа в рамках сеанса приложения.</param>
/// <param name="Title">Заголовок документа, отображаемый в UI.</param>
/// <param name="PathName">Полный путь к файлу документа.</param>
public sealed record DocumentIdentity(
    string Key,
    string Title,
    string PathName);