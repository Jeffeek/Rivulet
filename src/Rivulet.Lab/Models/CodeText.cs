namespace Rivulet.Lab.Models;

/// <summary>Small helper for building multi-line code snippets from plain strings.</summary>
public static class CodeText
{
    public static string Lines(params string[] lines) => string.Join('\n', lines);
}
