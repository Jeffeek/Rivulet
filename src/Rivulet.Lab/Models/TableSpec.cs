namespace Rivulet.Lab.Models;

/// <summary>Parses the "table (col1, col2, …)" text used by the SQL provider demos.</summary>
internal static class TableSpec
{
    public const string DefaultTableInput = "users (id, name, email)";
    private const string DefaultTableName = "users";
    public static readonly IReadOnlyList<string> DefaultColumns = ["id", "name", "email"];

    public static (string Name, List<string> Columns) Parse(string? table)
    {
        var text = (table ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
            text = DefaultTableInput;

        var open = text.IndexOf('(');
        if (open < 0)
            return (text, [.. DefaultColumns]);

        var name = text[..open].Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = DefaultTableName;
        var close = text.IndexOf(')', open);
        var inside = close > open ? text[(open + 1)..close] : text[(open + 1)..];
        var cols = inside.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (cols.Count == 0)
            cols = [.. DefaultColumns];
        return (name, cols);
    }

    /// <summary>Returns the unqualified table name ("public.users" → "users").</summary>
    public static string LeafName(string? table)
    {
        var (name, _) = Parse(table);
        var dot = name.LastIndexOf('.');
        return dot >= 0 ? name[(dot + 1)..] : name;
    }
}
