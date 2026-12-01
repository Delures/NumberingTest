namespace NumberingPlugin.Application.Models;

public sealed record DocumentIdentity(
    string Key,
    string Title,
    string PathName);