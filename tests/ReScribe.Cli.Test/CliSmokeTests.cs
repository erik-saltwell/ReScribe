namespace ReScribe.Cli.Test;

public sealed class CliSmokeTests
{
    [Fact]
    public async Task Help_ExitsZeroAndListsCoreCommands()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await CliApp.RunAsync(["--help"], stdout, stderr);

        Assert.Equal(0, exitCode);
        var output = stdout.ToString();
        Assert.Contains("check", output);
        Assert.Contains("update", output);
        Assert.Contains("accept", output);
        Assert.Contains("clean", output);
        Assert.Contains("stats", output);
        Assert.Contains("install-skill", output);
    }

    [Fact]
    public async Task Version_ExitsZeroAndOutputsVersionString()
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var exitCode = await CliApp.RunAsync(["--version"], stdout, stderr);

        Assert.Equal(0, exitCode);
        Assert.False(string.IsNullOrWhiteSpace(stdout.ToString()));
    }
}
