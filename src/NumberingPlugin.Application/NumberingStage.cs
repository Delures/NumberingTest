namespace NumberingPlugin.Application;

/// <summary>
/// Этап выполнения операции нумерации — для прогресса в UI.
/// </summary>
public enum NumberingStage
{
    /// <summary>Сбор элементов из модели.</summary>
    Collecting,

    /// <summary>Сортировка и построение плана.</summary>
    Planning,

    /// <summary>Запись номеров в модель.</summary>
    Writing,

    /// <summary>Операция завершена.</summary>
    Completed
}
