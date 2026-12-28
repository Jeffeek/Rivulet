using System.Data.Common;
using Rivulet.Base.Tests;
using Rivulet.Sql.Internal;

namespace Rivulet.Sql.Tests.Internal;

public sealed class SqlConnectionHelperTests
{
    [Fact]
    public async Task ExecuteWithConnectionAsync_WhenConfiguringCommandThrows_ShouldDisposeCommand()
    {
        var disposed = false;

        await Assert.ThrowsAsync<FormatException>(async () => await SqlConnectionHelper.ExecuteWithConnectionAsync(
            static () => new TestDbConnection(),
            "SELECT 1",
            new(),
            static (_, _) => ValueTask.FromResult(0),
            TestContext.Current.CancellationToken,
            command =>
            {
                ((DbCommand)command).Disposed += (_, _) => disposed = true;
                throw new FormatException("bad parameter");
            }));

        disposed.ShouldBeTrue();
    }
}
