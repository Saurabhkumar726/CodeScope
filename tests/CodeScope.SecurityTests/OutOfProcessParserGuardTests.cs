using CodeScope.AnalysisEngine;
using Xunit;

namespace CodeScope.SecurityTests;

public class OutOfProcessParserGuardTests
{
    [Fact]
    public async Task OutOfProcessParserGuard_RunsCommandSafelyAndCapturesOutput()
    {
        var result = await OutOfProcessParserGuard.RunIsolatedAsync(
            "dotnet",
            ["--version"],
            TimeSpan.FromSeconds(15));

        Assert.True(result.Succeeded);
        Assert.False(result.TimedOut);
        Assert.Equal(0, result.ExitCode);
        Assert.False(string.IsNullOrWhiteSpace(result.StdOut));
    }
}
