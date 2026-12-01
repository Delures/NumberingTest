namespace NumberingPlugin.Domain.Models;

public sealed record SequenceToken(int PaddingWidth) : TemplateToken;