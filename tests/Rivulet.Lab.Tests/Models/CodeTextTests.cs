using Rivulet.Lab.Models;

namespace Rivulet.Lab.Tests.Models;

public sealed class CodeTextTests
{
    [Fact]
    public void Lines_JoinsWithLineFeeds()
    {
        CodeText.Lines("var a = 1;", "", "var b = 2;").ShouldBe("var a = 1;\n\nvar b = 2;");
        CodeText.Lines().ShouldBeEmpty();
    }
}
