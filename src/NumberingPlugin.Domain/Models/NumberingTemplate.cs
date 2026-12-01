using System.Globalization;
using System.Text;

namespace NumberingPlugin.Domain.Models;

/// <summary>
/// Разобранный шаблон нумерации.
/// </summary>
public sealed class NumberingTemplate
{
    public string RawPattern { get; }
    public IReadOnlyList<TemplateToken> Tokens { get; }

    public NumberingTemplate(string rawPattern, IReadOnlyList<TemplateToken> tokens)
    {
        RawPattern = rawPattern;
        Tokens = tokens;
    }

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