using NumberingPlugin.Domain.Models;

namespace NumberingPlugin.Domain.Services;

public interface ITemplateParser
{
    TemplateValidationResult Parse(string? pattern);
}
