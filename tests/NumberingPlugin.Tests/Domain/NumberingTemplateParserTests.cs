using NumberingPlugin.Domain.Services;

namespace NumberingPlugin.Tests.Domain;

public sealed class NumberingTemplateParserTests
{
    private readonly NumberingTemplateParser _parser = new();

    [Fact]
    public void Parse_ValidStandardTemplate_FormatsCorrectly()
    {
        var result = _parser.Parse("Д-{Уровень}-{N:000}");

        Assert.True(result.IsValid);
        Assert.NotNull(result.Template);
        Assert.Empty(result.Errors);
        Assert.Equal("Д-Этаж 1-007", result.Template!.Format("Этаж 1", 7));
    }

    [Fact]
    public void Parse_ValidEnglishTokensAndNoPadding_FormatsCorrectly()
    {
        var result = _parser.Parse("{level}.{n}");

        Assert.True(result.IsValid);
        Assert.Equal("L2.12", result.Template!.Format("L2", 12));
    }

    [Fact]
    public void Parse_EscapedBraces_FormatsLiteralBraces()
    {
        var result = _parser.Parse("{{A}}-{N:00}");

        Assert.True(result.IsValid);
        Assert.Equal("{A}-05", result.Template!.Format("1", 5));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Parse_EmptyPattern_ReturnsError(string? pattern)
    {
        var result = _parser.Parse(pattern);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData("Д-{Уровень}")]
    [InlineData("Д-{Уровень}-{N:000")]
    [InlineData("Д-{Уровень}-N:000}")]
    [InlineData("Д-{Уровень}-{N:abc}")]
    [InlineData("Д-{Уровень}-{N:0000000000}")]
    [InlineData("Д-{Категория}-{N:000}")]
    [InlineData("Д-{}-{N:000}")]
    [InlineData("Д-{{Уровень}-{N:00}")]
    public void Parse_InvalidPattern_ReturnsErrorsImmediately(string pattern)
    {
        var result = _parser.Parse(pattern);

        Assert.False(result.IsValid);
        Assert.Null(result.Template);
        Assert.NotEmpty(result.Errors);
    }
}
