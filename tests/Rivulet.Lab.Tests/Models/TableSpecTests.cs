using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class TableSpecTests
{
    [
        Theory,
        InlineData(null, "users", "id|name|email"),
        InlineData("   ", "users", "id|name|email"), InlineData("orders", "orders", "id|name|email"),
        InlineData(" orders ( a , b ,, c ) ", "orders", "a|b|c"),
        InlineData("(a, b)", "users", "a|b"),
        InlineData("orders (a, b", "orders", "a|b"),
        InlineData("orders ()", "orders", "id|name|email")
    ]
    public void Parse_ReadsNameAndColumnsWithFallbacks(string? input, string name, string columns)
    {
        var (parsedName, parsedColumns) = TableSpec.Parse(input);

        parsedName.ShouldBe(name);
        string.Join('|', parsedColumns).ShouldBe(columns);
    }

    [Fact]
    public void Parse_DefaultColumns_AreACopy()
    {
        TableSpec.Parse("t").Columns.Add("extra");

        TableSpec.DefaultColumns.ShouldBe(["id", "name", "email"]);
    }

    [
        Theory,
        InlineData("public.users (id)", "users"),
        InlineData("db.dbo.Orders", "Orders"),
        InlineData("orders", "orders"),
        InlineData(null, "users")
    ]
    public void LeafName_DropsQualifiers(string? input, string expected) =>
        TableSpec.LeafName(input).ShouldBe(expected);
}
