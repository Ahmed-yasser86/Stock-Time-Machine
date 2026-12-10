using System.Net;
using Microsoft.Extensions.Configuration;
using Xunit;
using StockTimeMachine.Web.Networking;

namespace StockTimeMachine.Tests;

// Forwarded headers are only trustworthy when the immediate peer is a known
// proxy. The setup must keep the framework's loopback defaults and add only
// explicitly configured proxies - never clear the known sets (that would let
// any client spoof X-Forwarded-For and dodge the per-IP limiter).
public class ForwardedHeadersSetupTests
{
    [Fact]
    public void Default_KeepsLoopbackTrust()
    {
        var options = ForwardedHeadersSetup.Build(new ConfigurationBuilder().Build());

        Assert.NotEmpty(options.KnownProxies);
        Assert.NotEmpty(options.KnownNetworks);
        Assert.Contains(options.KnownProxies, IPAddress.IsLoopback);
    }

    [Fact]
    public void ConfiguredProxy_IsAddedWithoutDroppingDefaults()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:KnownProxies"] = "10.0.0.5, 192.168.1.10",
        }).Build();

        var options = ForwardedHeadersSetup.Build(config);

        Assert.Contains(options.KnownProxies, p => p.Equals(IPAddress.Parse("10.0.0.5")));
        Assert.Contains(options.KnownProxies, p => p.Equals(IPAddress.Parse("192.168.1.10")));
        Assert.Contains(options.KnownProxies, IPAddress.IsLoopback);
    }

    [Fact]
    public void InvalidProxyEntries_AreIgnored()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:KnownProxies"] = "not-an-ip",
        }).Build();

        var options = ForwardedHeadersSetup.Build(config);

        Assert.All(options.KnownProxies, p => Assert.True(p.Equals(IPAddress.IPv6Loopback) || IPAddress.IsLoopback(p)));
    }
}
