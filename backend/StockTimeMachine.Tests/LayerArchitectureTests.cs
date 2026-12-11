using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;
using StockTimeMachine;

namespace StockTimeMachine.Tests;

// ARCH-001: the dependency rule must be structural, not documentation.
// The layers share one assembly and one flat namespace, so layer membership is
// read from the source tree and cross-layer references are matched by the type
// names each layer declares. A deliberate Domain -> Infrastructure reference
// (or any new cross-layer edge) fails here.
public class LayerArchitectureTests
{
    private static readonly string CoreRoot = FindCoreRoot();
    private static readonly string BackendRoot = Path.GetDirectoryName(CoreRoot)!;
    private static readonly string WebRoot = Path.Combine(BackendRoot, "StockTimeMachine.Web");

    private static readonly Regex TypeDeclaration = new(
        @"^\s*(?:public|internal|private|protected)?\s*(?:sealed\s+|abstract\s+|static\s+|partial\s+|readonly\s+|file\s+)*(?:class|interface|record|struct|enum)\s+([A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Multiline | RegexOptions.Compiled);

    private static string FindCoreRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "backend", "StockTimeMachine");
            if (File.Exists(Path.Combine(candidate, "StockTimeMachine.csproj")))
                return candidate;
            dir = dir.Parent;
        }
        throw new InvalidOperationException(
            $"Could not locate backend/StockTimeMachine from {AppContext.BaseDirectory}");
    }

    private static IEnumerable<string> SourceFiles(string root) =>
        Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    // Comments are stripped first: prose that names a type is not a dependency.
    private static string StripComments(string text)
    {
        text = Regex.Replace(text, @"/\*.*?\*/", "", RegexOptions.Singleline);
        return Regex.Replace(text, @"(?m)//.*$", "");
    }

    private static HashSet<string> DeclaredTypes(string layerDirectory)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in SourceFiles(layerDirectory))
            foreach (Match match in TypeDeclaration.Matches(StripComments(File.ReadAllText(file))))
                names.Add(match.Groups[1].Value);
        return names;
    }

    private static void AssertNoReferences(
        string fromDirectory,
        HashSet<string> fromTypes,
        HashSet<string> toTypes,
        string label,
        params (string File, string Type)[] documentedExceptions)
    {
        var violations = new List<string>();
        foreach (var file in SourceFiles(fromDirectory))
        {
            var fileName = Path.GetFileName(file);
            var text = StripComments(File.ReadAllText(file));
            foreach (var type in toTypes)
            {
                if (fromTypes.Contains(type))
                    continue;
                if (documentedExceptions.Contains((fileName, type)))
                    continue;
                if (Regex.IsMatch(text, $@"\b{Regex.Escape(type)}\b"))
                    violations.Add($"{fileName}: {type}");
            }
        }

        Assert.True(violations.Count == 0,
            $"{label} must have no cross-layer references, found:{Environment.NewLine}  " +
            string.Join(Environment.NewLine + "  ", violations.Distinct().OrderBy(v => v, StringComparer.Ordinal)));
    }

    [Fact]
    public void Domain_DoesNotReferenceInfrastructure()
    {
        var domain = DeclaredTypes(Path.Combine(CoreRoot, "Domain"));
        var infrastructure = DeclaredTypes(Path.Combine(CoreRoot, "Infrastructure"));

        AssertNoReferences(Path.Combine(CoreRoot, "Domain"), domain, infrastructure, "Domain -> Infrastructure");
    }

    [Fact]
    public void Domain_DoesNotReferenceApplication_ExceptDocumentedArch004()
    {
        var domain = DeclaredTypes(Path.Combine(CoreRoot, "Domain"));
        var application = DeclaredTypes(Path.Combine(CoreRoot, "Application"));

        // ARCH-004 (pending merge): HistoricalSnapshot defaults NewsSource from
        // NewsSources, and its NewsRelevance property name collides with the
        // Application helper. Both are known and must not grow.
        AssertNoReferences(
            Path.Combine(CoreRoot, "Domain"), domain, application, "Domain -> Application",
            ("HistoricalSnapshot.cs", "NewsSources"),
            ("HistoricalSnapshot.cs", "NewsRelevance"));
    }

    [Fact]
    public void Application_DoesNotReferenceInfrastructure()
    {
        var application = DeclaredTypes(Path.Combine(CoreRoot, "Application"));
        var infrastructure = DeclaredTypes(Path.Combine(CoreRoot, "Infrastructure"));

        AssertNoReferences(Path.Combine(CoreRoot, "Application"), application, infrastructure, "Application -> Infrastructure");
    }

    [Fact]
    public void PersistenceContext_IsConfinedToInfrastructureAndHostComposition()
    {
        var violations = new List<string>();

        // Core: the DbContext may only appear under Infrastructure/.
        foreach (var file in SourceFiles(CoreRoot))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}Infrastructure{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                continue;
            if (Regex.IsMatch(StripComments(File.ReadAllText(file)), @"\bStockTimeMachineDbContext\b"))
                violations.Add(Path.GetRelativePath(CoreRoot, file));
        }

        // Web: only the composition root and the health probes may touch it.
        foreach (var file in SourceFiles(WebRoot))
        {
            var relative = Path.GetRelativePath(WebRoot, file);
            if (relative == "Program.cs" || relative.StartsWith("Health" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;
            if (Regex.IsMatch(StripComments(File.ReadAllText(file)), @"\bStockTimeMachineDbContext\b"))
                violations.Add("Web/" + relative);
        }

        Assert.True(violations.Count == 0,
            "DbContext escaped Infrastructure/composition:" + Environment.NewLine + "  " +
            string.Join(Environment.NewLine + "  ", violations));
    }

    [Fact]
    public void Controllers_DependOnAbstractionsNotInfrastructure()
    {
        var infrastructureTypes = DeclaredTypes(Path.Combine(CoreRoot, "Infrastructure"));
        var controllers = typeof(Program).Assembly.GetTypes()
            .Where(t => t.Namespace == "StockTimeMachine.Web.Controllers" && !t.IsAbstract && t.IsClass)
            .ToArray();
        Assert.NotEmpty(controllers);

        var violations = new List<string>();
        foreach (var controller in controllers)
            foreach (var constructor in controller.GetConstructors())
                foreach (var parameter in constructor.GetParameters())
                {
                    var type = parameter.ParameterType;
                    if (type == typeof(StockTimeMachineDbContext) || infrastructureTypes.Contains(type.Name))
                        violations.Add($"{controller.Name}({type.Name})");
                }

        Assert.True(violations.Count == 0,
            "Controllers must not depend on Infrastructure concretes:" + Environment.NewLine + "  " +
            string.Join(Environment.NewLine + "  ", violations.Distinct()));
    }
}
