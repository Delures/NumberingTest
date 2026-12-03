using System.Globalization;
using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services.Preview;

/// <summary>
/// Минималистичный векторный шрифт для отрисовки порядковых номеров (1, 2, 3...)
/// в 2D-сцене предпросмотра через отрезки <see cref="PreviewLineKind.OrderLabel"/>.
/// </summary>
internal static class PreviewVectorFont
{
    /// <summary>Возвращает точное количество векторных штрихов для числа <paramref name="number"/>.</summary>
    public static int CountNumberLabelSegments(int number)
    {
        string text = number.ToString(CultureInfo.InvariantCulture);
        int total = 0;
        for (int i = 0; i < text.Length; i++)
        {
            total += GetDigitSegmentCount(text[i]);
        }
        return total;
    }

    /// <summary>Возвращает число штрихов для одной цифры (соответствует <see cref="EmitDigit"/>).</summary>
    public static int GetDigitSegmentCount(char digit) => digit switch
    {
        '0' => 4,
        '1' => 2,
        '2' => 5,
        '3' => 4,
        '4' => 3,
        '5' => 5,
        '6' => 5,
        '7' => 2,
        '8' => 5,
        '9' => 5,
        _ => 0
    };

    /// <summary>Добавляет векторные штрихи десятичного числа начиная от левого нижнего угла (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static void EmitNumber(
        int number,
        double x,
        double y,
        double width,
        double height,
        double spacing,
        List<PreviewSegment2D> segments)
    {
        string text = number.ToString(CultureInfo.InvariantCulture);
        double advance = width + spacing;

        for (int d = 0; d < text.Length; d++)
        {
            EmitDigit(text[d], x + d * advance, y, width, height, segments);
        }
    }

    /// <summary>Добавляет векторные штрихи одной десятичной цифры в левом нижнем углу (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public static void EmitDigit(
        char digit,
        double x,
        double y,
        double w,
        double h,
        List<PreviewSegment2D> segments)
    {
        double midY = y + h * 0.5;
        double topY = y + h;
        double rightX = x + w;

        switch (digit)
        {
            case '0':
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, y, PreviewLineKind.OrderLabel));
                break;
            case '1':
                double cx = x + w * 0.5;
                segments.Add(new PreviewSegment2D(cx, y, cx, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x + w * 0.2, y + h * 0.8, cx, topY, PreviewLineKind.OrderLabel));
                break;
            case '2':
                segments.Add(new PreviewSegment2D(x, topY, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, midY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, x, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                break;
            case '3':
                segments.Add(new PreviewSegment2D(x, topY, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                break;
            case '4':
                segments.Add(new PreviewSegment2D(x, topY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, rightX, y, PreviewLineKind.OrderLabel));
                break;
            case '5':
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, midY, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, x, y, PreviewLineKind.OrderLabel));
                break;
            case '6':
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, midY, x, midY, PreviewLineKind.OrderLabel));
                break;
            case '7':
                segments.Add(new PreviewSegment2D(x, topY, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x + w * 0.35, y, PreviewLineKind.OrderLabel));
                break;
            case '8':
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                break;
            case '9':
                segments.Add(new PreviewSegment2D(x, y, rightX, y, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, y, rightX, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(rightX, topY, x, topY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, topY, x, midY, PreviewLineKind.OrderLabel));
                segments.Add(new PreviewSegment2D(x, midY, rightX, midY, PreviewLineKind.OrderLabel));
                break;
        }
    }
}
