namespace NumberingPlugin.Application.Abstractions;

/// <summary>
/// Порт журналирования: диагностика, ошибки и [PERF]-замеры длительности операций.
/// </summary>
public interface IAppLogger
{
    /// <summary>Записывает информационное сообщение.</summary>
    void Info(string message);

    /// <summary>Записывает предупреждение.</summary>
    void Warning(string message);

    /// <summary>Записывает ошибку, опционально с исключением.</summary>
    void Error(string message, Exception? exception = null);

    /// <summary>
    /// Записывает длительность операции — источник [PERF]-статистики в логе.
    /// </summary>
    /// <param name="operationName">Имя операции (LoadCategory, ComputePlan, ApplyNumbering и т.д.).</param>
    /// <param name="elapsedMs">Длительность в миллисекундах.</param>
    /// <param name="details">Дополнительный контекст: категория, количества элементов.</param>
    void Performance(string operationName, long elapsedMs, string? details = null);
}
