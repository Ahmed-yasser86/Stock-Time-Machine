using System.Runtime.CompilerServices;
using Xunit;

namespace StockTimeMachine.Tests;

// The SPA talks to the API on a different origin, so the nginx CSP must allow
// those origins in connect-src (fetch and EventSource are both governed by it).
// nginx also drops inherited add_header directives in any location that
// declares its own, so the entry document must not lose the security headers.
public class NginxConfigTests
{
    private static string NginxConf()
    {
        var testDir = Path.GetDirectoryName(ThisFile())!;
        var repoRoot = Path.GetFullPath(Path.Combine(testDir, "..", ".."));
        return File.ReadAllText(Path.Combine(repoRoot, "frontend", "nginx.conf"));
    }

    [Fact]
    public void ConnectSrc_AllowsTheApiOrigins()
    {
        var csp = NginxConf()
            .Split('\n')
            .Single(line => line.Contains("Content-Security-Policy", StringComparison.Ordinal));

        Assert.Contains("connect-src", csp);
        Assert.Contains("'self'", csp);
        Assert.Contains("http://localhost:5251", csp);
        Assert.Contains("http://localhost:8080", csp);
        Assert.Contains("http://stocksapp-service", csp);
    }

    [Fact]
    public void IndexHtmlLocation_DoesNotDropInheritedSecurityHeaders()
    {
        var conf = NginxConf();
        var block = LocationBlock(conf, "location = /index.html");

        // A location-level add_header disables inheritance of every
        // server-level add_header. Cache control must come from `expires`.
        Assert.DoesNotContain("add_header", block);
        Assert.Contains("expires", block);
    }

    private static string LocationBlock(string conf, string header)
    {
        var start = conf.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, $"missing {header}");
        var open = conf.IndexOf('{', start);
        var depth = 0;
        for (var i = open; i < conf.Length; i++)
        {
            if (conf[i] == '{') depth++;
            else if (conf[i] == '}' && --depth == 0)
                return conf.Substring(open, i - open + 1);
        }
        throw new InvalidOperationException("unbalanced nginx block");
    }

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
