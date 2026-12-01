namespace NumberingPlugin.Application.Abstractions;

public interface IAppLogger
{
    void Info(string message);
    void Warning(string message);
    void Error(string message, Exception? exception = null);
    void Performance(string operationName, long elapsedMs, string? details = null);
}
