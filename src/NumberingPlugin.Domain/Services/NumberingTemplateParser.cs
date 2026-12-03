using System.Globalization;
using System.Text;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Парсер и валидатор строковых шаблонов нумерации.
/// Поддерживает подстановки {Уровень} ({Level}), {N}, {N:3} (число = мин. ширина)
/// и экранирование обратным слэшем: \{ → «{», \} → «}», \\ → «\».
/// </summary>
public sealed class NumberingTemplateParser : ITemplateParser
{
    /// <summary>
    /// Разбирает шаблон посимвольно и накапливает все найденные ошибки (не только первую).
    /// </summary>
    /// <inheritdoc/>
    public TemplateValidationResult Parse(string? pattern)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(pattern))
        {
            errors.Add("Шаблон номера не может быть пустым.");
            return new TemplateValidationResult(false, null, errors);
        }

        string input = pattern!;
        var tokens = new List<TemplateToken>();
        var literal = new StringBuilder();
        bool hasSequenceToken = false;

        int i = 0;
        while (i < input.Length)
        {
            char ch = input[i];

            if (ch == '\\')
            {
                // Экранирование: следующий символ — литерал; висячий слэш в конце — просто «\».
                if (i + 1 < input.Length)
                {
                    literal.Append(input[i + 1]);
                    i += 2;
                }
                else
                {
                    literal.Append('\\');
                    i++;
                }

                continue;
            }

            if (ch == '{')
            {
                FlushLiteral(literal, tokens);
                int tokenStart = i;
                int close = input.IndexOf('}', i + 1);
                if (close < 0)
                {
                    errors.Add($"Незакрытая фигурная скобка '{{' на позиции {tokenStart + 1}.");
                    break;
                }

                string rawToken = input.Substring(i + 1, close - i - 1).Trim();
                i = close + 1;

                if (rawToken.Length == 0)
                {
                    errors.Add($"Пустая подстановка '{{}}' на позиции {tokenStart + 1}.");
                    continue;
                }

                if (TryParseToken(rawToken, out TemplateToken? parsedToken, out string? tokenError))
                {
                    if (parsedToken is SequenceToken)
                    {
                        hasSequenceToken = true;
                    }

                    tokens.Add(parsedToken!);
                }
                else if (tokenError is not null)
                {
                    errors.Add(tokenError);
                }

                continue;
            }

            // Одиночная «}» вне токена — обычный литерал (экранирование здесь не требуется).
            literal.Append(ch);
            i++;
        }

        FlushLiteral(literal, tokens);

        if (!hasSequenceToken)
        {
            errors.Add("Шаблон должен содержать счётчик {N} или {N:3}.");
        }

        if (errors.Count > 0)
        {
            return new TemplateValidationResult(false, null, errors);
        }

        return new TemplateValidationResult(true, new NumberingTemplate(input, tokens), errors);
    }

    private static void FlushLiteral(StringBuilder builder, List<TemplateToken> tokens)
    {
        if (builder.Length == 0)
        {
            return;
        }

        tokens.Add(new LiteralToken(builder.ToString()));
        builder.Clear();
    }

    private static bool TryParseToken(string rawToken, out TemplateToken? token, out string? error)
    {
        token = null;
        error = null;

        if (rawToken.Equals("Уровень", StringComparison.OrdinalIgnoreCase)
            || rawToken.Equals("Level", StringComparison.OrdinalIgnoreCase))
        {
            token = new LevelToken();
            return true;
        }

        if (rawToken.Equals("N", StringComparison.OrdinalIgnoreCase))
        {
            token = new SequenceToken(null);
            return true;
        }

        int colonIndex = rawToken.IndexOf(':');
        if (colonIndex > 0)
        {
            string key = rawToken.Substring(0, colonIndex).Trim();
            string format = rawToken.Substring(colonIndex + 1).Trim();

            if (key.Equals("N", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(format, NumberStyles.None, CultureInfo.InvariantCulture, out int width)
                    && width >= 1)
                {
                    token = new SequenceToken(width);
                    return true;
                }

                error = $"Неверный формат разрядности '{{{rawToken}}}'. Используйте {{N:3}} (число от 1).";
                return false;
            }
        }

        error = $"Неизвестная подстановка '{{{rawToken}}}'. Доступны: {{Уровень}}, {{N}}, {{N:3}}.";
        return false;
    }
}
