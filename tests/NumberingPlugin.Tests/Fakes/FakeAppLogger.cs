using NumberingPlugin.Application.Abstractions;

namespace NumberingPlugin.Tests.Fakes;

internal sealed class FakeAppLogger : IAppLogger
{
    public List<string> Errors { get; } = new();
    public List<string> PerfLogs { get; } = new();

    public void Info(string message) { }
    public void Warning(string message) { }
    public void Error(string message, Exception? exception = null) => Errors.Add(message);
    public void Performance(string operationName, long elapsedMs, string? details = null) =>
        PerfLogs.Add($"{operationName}: {elapsedMs}ms ({details})");
}