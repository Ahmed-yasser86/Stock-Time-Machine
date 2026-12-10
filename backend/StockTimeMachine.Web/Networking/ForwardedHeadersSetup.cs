using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace StockTimeMachine.Web.Networking;

// Forwarded-header trust is opt-in and bounded. The framework already trusts
// loopback only; this keeps those defaults and adds explicitly configured
// proxies. It must never clear the known sets, because trusting every peer
// lets any client spoof X-Forwarded-For and evade the per-IP limiter.
public static class ForwardedHeadersSetup
{
    public static ForwardedHeadersOptions Build(IConfiguration config)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        };
        foreach (var entry in (config["Security:KnownProxies"] ?? "")
                     .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(entry, out var address))
                options.KnownProxies.Add(address);
        }
        return options;
    }
}
