using System.Globalization;
using System.Text;

namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Разобранный шаблон нумерации.
/// </summary>
public sealed class NumberingTemplate
{
    /// <summary>Исходная строка шаблона, как ее ввел пользователь.</summary>
    public string RawPattern { get; }

    /// <summary>Упорядоченный список токенов, полученный парсером из <see cref="RawPattern"/>.</summary>
    public IReadOnlyList<TemplateToken> Tokens { get; }

    public NumberingTemplate(string rawPattern, IReadOnlyList<TemplateToken> tokens)
    {
        RawPattern = rawPattern;
        Tokens = tokens;
    }

    /// <summary>
    /// Рендерит строку номера: литеральные токены выводятся как есть, <see cref="LevelToken"/> заменяется именем уровня,
    /// <see cref="SequenceToken"/> — значением счетчика с дополнением нулями до <see cref="SequenceToken.PaddingWidth"/>.
    /// </summary>
    /// <param name="levelName">Имя уровня для подстановки (обычно <see cref="ElementSnapshot.TemplateLevelName"/>).</param>
    /// <param name="sequenceNumber">Значение счетчика внутри уровня.</param>
    /// <returns>Итоговая строка номера (форматирование в инвариантной культуре).</returns>
    public string Format(string levelName, int sequenceNumber)
    {
        var sb = new StringBuilder(32);
        for (int i = 0; i < Tokens.Count; i++)
        {
            switch (Tokens[i])
            {
                case LiteralToken literal:
                    sb.Append(literal.Text);
                    break;
                case LevelToken:
                    sb.Append(levelName);
                    break;
                case SequenceToken seq:
                    if (seq.PaddingWidth > 1)
                    {
                        sb.Append(sequenceNumber.ToString("D" + seq.PaddingWidth, CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        sb.Append(sequenceNumber.ToString(CultureInfo.InvariantCulture));
                    }
                    break;
            }
        }

        return sb.ToString();
    }
}