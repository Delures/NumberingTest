using System.Text;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

/// <summary>
/// Парсер и валидатор строковых шаблонов нумерации.
/// Поддерживает подстановки {Уровень} ({Level}), {N}, {N:000} и экранирование {{ / }}.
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
        var literalBuilder = new StringBuilder();
        bool hasSequenceToken = false;

        int i = 0;
        while (i < input.Length)
        {
            char ch = input[i];
            if (ch == '{')
            {
                if (i + 1 < input.Length && input[i + 1] == '{')
                {
                    literalBuilder.Append('{');
                    i += 2;
                    continue;
                }

                FlushLiteral(literalBuilder, tokens);
                int tokenStart = i;
                i++;

                var placeholderBuilder = new StringBuilder();
                bool closed = false;
                while (i < input.Length)
                {
                    char inner = input[i];
                    if (inner == '{')
                    {
                        errors.Add($"Недопустимая вложенная скобка '{{' на позиции {i + 1}.");
                        break;
                    }

                    if (inner == '}')
                    {
                        closed = true;
                        i++;
                        break;
                    }

                    placeholderBuilder.Append(inner);
                    i++;
                }

                if (!closed)
                {
                    if (errors.Count == 0)
                    {
                        errors.Add($"Незакрытая фигурная скобка '{{' на позиции {tokenStart + 1}.");
                    }
                    break;
                }

                string rawToken = placeholderBuilder.ToString().Trim();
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
            }
            else if (ch == '}')
            {
                if (i + 1 < input.Length && input[i + 1] == '}')
                {
                    literalBuilder.Append('}');
                    i += 2;
                    continue;
                }

                errors.Add($"Лишняя закрывающая скобка '}}' на позиции {i + 1}.");
                i++;
            }
            else
            {
                literalBuilder.Append(ch);
                i++;
            }
        }

        FlushLiteral(literalBuilder, tokens);

        if (!hasSequenceToken)
        {
            errors.Add("Шаблон должен содержать счетчик {N} или {N:000}.");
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
            token = new SequenceToken(1);
            return true;
        }

        int colonIndex = rawToken.IndexOf(':');
        if (colonIndex > 0)
        {
            string key = rawToken.Substring(0, colonIndex).Trim();
            string format = rawToken.Substring(colonIndex + 1).Trim();

            if (key.Equals("N", StringComparison.OrdinalIgnoreCase))
            {
                if (format.Length is >= 1 and <= 9 && IsAllZeros(format))
                {
                    token = new SequenceToken(format.Length);
                    return true;
                }

                error = $"Неверный формат разрядности '{{{rawToken}}}'. Используйте нули, например {{N:000}} (от 1 до 9 цифр).";
                return false;
            }
        }

        error = $"Неизвестная подстановка '{{{rawToken}}}'. Доступны: {{Уровень}}, {{N}}, {{N:000}}.";
        return false;
    }

    private static bool IsAllZeros(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] != '0')
            {
                return false;
            }
        }

        return true;
    }
}
