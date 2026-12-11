namespace StockTimeMachine;

// Filesystem adapter: resolves companies.json from the configured path, the
// app output folder or the source tree. All path probing lives here.
public sealed class JsonCompanyFileSource : ICompanyDirectorySource
{
    public string? Read()
    {
        var path = ResolveDataPath();
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private static string ResolveDataPath()
    {
        var configured = Environment.GetEnvironmentVariable("STM_DIRECTORY_PATH");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        var appRoot = AppContext.BaseDirectory;
        foreach (var rel in new[] { "Domain", "Directory" })
        {
            var c = Path.Combine(appRoot, rel, "companies.json");
            if (File.Exists(c)) return c;
        }
        foreach (var rel in new[] { "Domain", "Directory" })
        {
            var c = Path.Combine(appRoot, "..", "..", "..", "..", rel, "companies.json");
            if (File.Exists(c)) return Path.GetFullPath(c);
        }
        return Path.Combine(appRoot, "Domain", "companies.json");
    }
}
