using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class DemoSpecTests
{
    [Fact]
    public void FileNames_IncludeTheIndex()
    {
        DemoSpec.CsvInputFileName(2).ShouldBe("orders-2025-q2.csv");
        DemoSpec.CsvOutputFileName("enriched", 3).ShouldBe("enriched-q3.csv");
        DemoSpec.HttpDownloadPath(4).ShouldBe("/downloads/" + DemoSpec.HttpDownloadFileName(4));
        DemoSpec.HttpDownloadFileName(4).ShouldBe("file-4.bin");
        DemoSpec.IoFileName(7, ".json").ShouldBe("event-007.json");
    }

    [
        Theory,
        InlineData("SQL Server", "SqlServerOrders"),
        InlineData("PostgreSQL", "PostgresOrders"),
        InlineData("MySQL", "MySqlOrders"),
        InlineData("SQLite", "Orders"),
        InlineData(null, "Orders")
    ]
    public void SqlTableName_DependsOnProvider(string? provider, string table) =>
        DemoSpec.SqlTableName(provider).ShouldBe(table);

    [
        Theory,
        InlineData("UTF-8", "utf-8", 0, "new UTF8Encoding(false)"),
        InlineData("UTF-8 BOM", "utf-8", 3, "new UTF8Encoding(true)"),
        InlineData("ASCII", "us-ascii", 0, "Encoding.ASCII"),
        InlineData("Latin1", "iso-8859-1", 0, "Encoding.Latin1"),
        InlineData(null, "utf-8", 0, "new UTF8Encoding(false)")
    ]
    public void CsvEncoding_RuntimeAndSnippetAgree(
        string? name,
        string webName,
        int preamble,
        string expression
    )
    {
        var encoding = DemoSpec.ResolveCsvEncoding(name);

        encoding.WebName.ShouldBe(webName);
        encoding.GetPreamble().Length.ShouldBe(preamble);
        DemoSpec.CsvEncodingExpression(name).ShouldBe(expression);
    }

    [
        Theory,
        InlineData("en-US", "en-US", "CultureInfo.GetCultureInfo(\"en-US\")"),
        InlineData("de-DE", "de-DE", "CultureInfo.GetCultureInfo(\"de-DE\")"),
        InlineData("fr-FR", "fr-FR", "CultureInfo.GetCultureInfo(\"fr-FR\")"),
        InlineData("Invariant", "", "CultureInfo.InvariantCulture"),
        InlineData(" ", "", "CultureInfo.InvariantCulture"),
        InlineData(null, "", "CultureInfo.InvariantCulture")
    ]
    public void CsvCulture_RuntimeAndSnippetAgree(string? name, string cultureName, string expression)
    {
        DemoSpec.ResolveCsvCulture(name).Name.ShouldBe(cultureName);
        DemoSpec.CsvCultureExpression(name).ShouldBe(expression);
    }
}
