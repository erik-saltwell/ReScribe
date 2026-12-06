using ReScribe.Core.Config;

namespace ReScribe.Core.Test.Config;

internal sealed class TempWorkspace : IDisposable
{
    public string RootPath { get; }

    public TempWorkspace()
    {
        RootPath = Path.Combine(Path.GetTempPath(), $"rescribe-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(RootPath);
    }

    public string WriteFile(string relativePath, string content)
    {
        var fullPath = Path.Combine(RootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(fullPath, content);
        return fullPath;
    }

    public string CreateDirectory(string relativePath)
    {
        var fullPath = Path.Combine(RootPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(fullPath);
        return fullPath;
    }

    public void Dispose()
    {
        if (Directory.Exists(RootPath))
        {
            try
            {
                Directory.Delete(RootPath, recursive: true);
            }
            catch (IOException)
            {
                // Best-effort temp cleanup.
            }
        }
    }
}

internal sealed class FakeEnvironmentReader : IEnvironmentReader
{
    private readonly Dictionary<string, string> _vars;

    public FakeEnvironmentReader(IDictionary<string, string>? vars = null)
    {
        _vars = vars is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(vars, StringComparer.Ordinal);
    }

    public string? GetEnvironmentVariable(string name) =>
        _vars.TryGetValue(name, out var value) ? value : null;
}
