using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace StockTimeMachine.Tests;

// A test that constructs a bare HttpClient can silently reach the real network
// and become slow and non-deterministic. Every client must carry an explicit
// handler. This scans the test sources so a new bare client fails the suite.
public class NetworkHygieneTests
{
    [Fact]
    public void TestSources_DoNotConstructBareHttpClient()
    {
        var directory = Path.GetDirectoryName(ThisFile())!;
        var pattern = new Regex(@"new\s+HttpClient\s*\(\s*\)");
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file))
                continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (pattern.IsMatch(lines[i]))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
        }

        Assert.True(offenders.Count == 0,
            "HttpClient constructed without a handler in tests would allow real network calls:\n" +
            string.Join("\n", offenders));
    }

    private static bool IsBuildOutput(string file) =>
        file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
        file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
