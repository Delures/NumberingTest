namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Описание категории элементов для нумерации.
/// </summary>
/// <param name="Key">Устойчивый идентификатор категории — используется в настройках, логах и вызовах загрузки.</param>
/// <param name="DisplayName">Название категории, отображаемое в списке выбора UI.</param>
/// <param name="TargetParameterName">Название параметра, в который записывается номер (Mark/«Номер»); используется в UI и диагностике.</param>
/// <param name="DefaultTemplate">Шаблон нумерации по умолчанию — применяется, пока для категории нет сохраненных настроек.</param>
public sealed record CategoryDescriptor(
    string Key,
    string DisplayName,
    string TargetParameterName,
    string DefaultTemplate);
