using System.Globalization;
using System.Text;
using NumberingPlugin.Application.Abstractions;

namespace NumberingPlugin.Application.Infrastructure;

/// <summary>
/// Файловый логгер: дописывает строки в ежедневный файл numbering-yyyyMMdd.log
/// в %LocalAppData%\NumberingPlugin\logs. Формат: [время] [УРОВЕНЬ] сообщение.
/// Потокобезопасен (lock); любые ошибки записи проглатываются — логирование не должно ломать плагин.
/// </summary>
public sealed class FileAppLogger : IAppLogger
{
    private readonly string _logDirectory;
    private readonly object _sync = new();

    /// <summary>
    /// Создает логгер. <paramref name="logDirectory"/> — каталог логов;
    /// если не задан, используется <see cref="GetDefaultDirectory"/>.
    /// </summary>
    public FileAppLogger(string? logDirectory = null)
    {
        _logDirectory = string.IsNullOrWhiteSpace(logDirectory)
            ? GetDefaultDirectory()
            : logDirectory!;
    }

    /// <summary>Каталог логов по умолчанию: %LocalAppData%\NumberingPlugin\logs.</summary>
    public static string GetDefaultDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "NumberingPlugin", "logs");
    }

    public void Info(string message) => Write("INFO", message, null);

    public void Warning(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    /// <summary>Записывает [PERF]-строку вида «Операция: N ms | детали».</summary>
    public void Performance(string operationName, long elapsedMs, string? details = null)
    {
        string suffix = string.IsNullOrWhiteSpace(details) ? string.Empty : $" | {details}";
        Write("PERF", $"{operationName}: {elapsedMs} ms{suffix}", null);
    }

    /// <summary>Дописывает строку в файл текущего дня под блокировкой; исключение — стеком после сообщения.</summary>
    private void Write(string level, string message, Exception? exception)
    {
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(_logDirectory);
                string fileName = $"numbering-{DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log";
                string filePath = Path.Combine(_logDirectory, fileName);

                var sb = new StringBuilder();
                sb.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append("] ");
                sb.Append('[').Append(level).Append("] ");
                sb.AppendLine(message);
                if (exception is not null)
                {
                    sb.AppendLine(exception.ToString());
                }

                File.AppendAllText(filePath, sb.ToString(), Encoding.UTF8);
            }
            catch
            {
                // Логирование не должно ломать основной поток работы плагина.
            }
        }
    }
}
