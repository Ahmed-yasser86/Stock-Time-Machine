using System.Reflection;
using Xunit;

namespace StockTimeMachine.Tests;

// Separation guard for the offline reference-labeling study: the production
// Web and Application projects must never reference the harness. The harness
// is a standalone console tool with its own prompts and rubric.
public class ReferenceStudyIsolationTests
{
    private const string HarnessName = "SignalReferenceStudy";

    [Fact]
    public void ProductionProjectFiles_DoNotReferenceTheStudyHarness()
    {
        var root = RepoRoot();
        var production = new[]
        {
            Path.Combine(root, "backend", "StockTimeMachine.Web", "StockTimeMachine.Web.csproj"),
            Path.Combine(root, "backend", "StockTimeMachine", "StockTimeMachine.csproj"),
        };

        foreach (var file in production)
        {
            Assert.True(File.Exists(file), file);
            Assert.DoesNotContain(HarnessName, File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ProductionAssemblies_DoNotReferenceTheStudyHarness()
    {
        Assert.DoesNotContain(HarnessName, ReferencedNames(typeof(Program).Assembly));
        Assert.DoesNotContain(HarnessName, ReferencedNames(typeof(HistoricalSnapshot).Assembly));
    }

    [Fact]
    public void ProductionSources_DoNotMentionTheStudyHarness()
    {
        var root = RepoRoot();
        foreach (var dir in new[]
                 {
                     Path.Combine(root, "backend", "StockTimeMachine.Web"),
                     Path.Combine(root, "backend", "StockTimeMachine"),
                 })
        {
            foreach (var file in EnumerateSources(dir))
            {
                Assert.DoesNotContain(HarnessName, File.ReadAllText(file), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void StudyHarness_DoesNotReferenceTheWebHost()
    {
        var root = RepoRoot();
        var harness = Path.Combine(
            root, "backend", "StockTimeMachine.SignalReferenceStudy",
            "StockTimeMachine.SignalReferenceStudy.csproj");

        Assert.True(File.Exists(harness), harness);
        Assert.DoesNotContain("StockTimeMachine.Web", File.ReadAllText(harness), StringComparison.Ordinal);
    }

    private static string[] ReferencedNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").ToArray();

    private static IEnumerable<string> EnumerateSources(string directory) =>
        Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "backend", "StockTimeMachine.Web", "StockTimeMachine.Web.csproj")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repository root not found from " + AppContext.BaseDirectory);
    }
}
