using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Serilog;
using StockTimeMachine;
using StockTimeMachine.Integrations;
using StockTimeMachine.Web.Hosting;
using StockTimeMachine.Web.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.Host.UseSerilog((HostBuilderContext context, IServiceProvider services, LoggerConfiguration loggerConfiguration) =>
{
    loggerConfiguration.ReadFrom.Configuration(context.Configuration)
       .ReadFrom.Services(services);
});

builder.Services.AddHttpClient();
builder.Services.AddControllers();
builder.Services.AddMemoryCache();
// Typed configuration at the composition root: consumers take IOptions<T>
// instead of reading raw string keys.
builder.Services.Configure<JobsOptions>(builder.Configuration.GetSection(JobsOptions.SectionName));
builder.Services.Configure<QdrantOptions>(builder.Configuration.GetSection(QdrantOptions.SectionName));
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection(GeminiOptions.SectionName));
// Per-dimension similarity contract + symbolic event layer. Every flag is
// default-off in appsettings, so the composition is inert until an operator
// turns a layer on.
builder.Services.Configure<SimilarityOptions>(builder.Configuration.GetSection(SimilarityOptions.SectionName));
builder.Services.AddSingleton<JwtTokenService>();
builder.Services.AddAuthentication(JwtCookieAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, JwtCookieAuthenticationHandler>(
        JwtCookieAuthenticationHandler.SchemeName, null);
builder.Services.AddAuthorization(options =>
{
    // Private by default: public endpoints opt out with AllowAnonymous.
    if (builder.Configuration.GetValue("Auth:RequireAuthentication", true))
        options.FallbackPolicy = new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .Build();
});
builder.Services.AddResponseCompression(options => options.EnableForHttps = true);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    // Tell a throttled client when to retry instead of a bare 429.
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return ValueTask.CompletedTask;
    };
    // Inbound throttle for the whole API surface: without it any client can
    // hammer the expensive endpoints (and the shared provider quotas).
    var permit = int.TryParse(builder.Configuration["RateLimiting:PermitLimit"], out var p) && p > 0 ? p : 120;
    // Per principal once authenticated, per IP otherwise.
    options.AddPolicy("api", context =>
    {
        var partition = context.User.Identity?.IsAuthenticated == true
            ? "user:" + (context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "unknown")
            : "ip:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        return RateLimitPartition.GetFixedWindowLimiter(partition, _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromSeconds(60),
            PermitLimit = permit,
            QueueLimit = 0,
        });
    });
});

builder.Services.AddHttpLogging(options =>
{
    // Method, path and status only: headers carry cookies, bearer tokens and
    // client fingerprints and must never reach the logs.
    options.LoggingFields = HttpLoggingFields.RequestMethod |
                            HttpLoggingFields.RequestPath |
                            HttpLoggingFields.ResponseStatusCode;
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        // Origins are deployment configuration, not a baked-in localhost list.
        var origins = (builder.Configuration["Cors:AllowedOrigins"]
                       ?? "http://localhost:3000,http://localhost:3001,http://localhost:5173,http://localhost:4173")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        policy.WithOrigins(origins)
              .AllowAnyHeader()
              .AllowAnyMethod()
              // The session cookie must travel with API calls and EventSource.
              .AllowCredentials();
    });
});

// One pool serves both the request-scoped context and IDbContextFactory
// consumers (the SSE job stream polls for up to an hour and must not hold a
// context for the whole request).
builder.Services.AddPooledDbContextFactory<StockTimeMachineDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("StockTimeMachineDb"),
        sqlOptions => sqlOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(10),
            errorNumbersToAdd: null)
    )
);
builder.Services.AddScoped(sp =>
    sp.GetRequiredService<IDbContextFactory<StockTimeMachineDbContext>>().CreateDbContext());

// Cross-replica provider budget: the composition root owns the concrete Redis
// store and hands it to the Application-layer registry. Unset or unreachable
// store => local-only rhythm (never a startup failure).
var sharedRateBudget = builder.Configuration["RateLimits:Shared:Connection"];
if (!string.IsNullOrWhiteSpace(sharedRateBudget))
{
    try
    {
        RateLimiterRegistry.UseSharedBudget(new RedisRateLimitShare(sharedRateBudget));
    }
    catch
    {
        // Degrade to the per-process rhythm; a limiter is not worth an outage.
    }
}

builder.Services.AddScoped<StockTimeMachine.Web.Health.IDatabaseHealthProbe, StockTimeMachine.Web.Health.DatabaseHealthProbe>();
builder.Services.AddScoped<IAppUserStore, AppUserStore>();

// SEC EDGAR requires a contact User-Agent on every request. Configured via
// SecEdgar:UserAgent — never hardcoded.
builder.Services.AddHttpClient<ISecEdgarProvider, SecEdgarProvider>((sp, client) =>
{
    var userAgent = sp.GetRequiredService<IConfiguration>()["SecEdgar:UserAgent"]
        ?? "StockTimeMachine/1.0 (contact: your@email.com)";
    // TryParseAdd: an operator-supplied value must be a valid User-Agent.
    // A false result leaves the header unset rather than crashing requests.
    client.DefaultRequestHeaders.UserAgent.TryParseAdd(userAgent);
});
builder.Services.AddHttpClient<AlphaVantageProvider>();
builder.Services.AddHttpClient<TwelveDataProvider>();
// Price source chain: Twelve Data first when configured, Alpha Vantage as the
// fallback. Empty Twelve Data config keeps the previous behavior exactly.
builder.Services.AddScoped<IAlphaVantageProvider>(sp =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var alpha = sp.GetRequiredService<AlphaVantageProvider>();
    if (string.IsNullOrWhiteSpace(config["TwelveData:ApiKey"]))
        return alpha;
    return new FallbackPriceProvider(
        sp.GetRequiredService<TwelveDataProvider>(), alpha,
        sp.GetRequiredService<ILogger<FallbackPriceProvider>>());
});
// Neutral price port for benchmark fetches: same configured chain, one
// scoped instance per request.
builder.Services.AddScoped<IPriceProvider>(sp => sp.GetRequiredService<IAlphaVantageProvider>());
// Benchmark closes are cached in BenchmarkPrices; the aftermath figure reads
// them through the fetch-or-cache service and the pure analyzer.
builder.Services.AddScoped<IBenchmarkPriceStore, BenchmarkPriceStore>();
builder.Services.AddScoped<IBenchmarkPriceService, BenchmarkPriceService>();
builder.Services.AddScoped<IAftermathService, AftermathService>();
// GDELT can hang: bound the wait so one slow source can never stall an
// investigation past the 504 handling.
builder.Services.AddHttpClient(nameof(GdeltNewsProvider), client =>
{
    client.Timeout = TimeSpan.FromSeconds(25);
});
builder.Services.AddHttpClient(nameof(GdeltCloudNewsProvider), client =>
{
    client.Timeout = TimeSpan.FromSeconds(25);
});

// News providers are singletons holding only long-lived HttpClient instances
// from the factory (no captive-dependency / socket-exhaustion risk). The user
// selects one per investigation via INewsProviderFactory — never mixed,
// never silently substituted.
builder.Services.AddSingleton<GdeltNewsProvider>(sp =>
    new GdeltNewsProvider(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(GdeltNewsProvider)),
        sp.GetRequiredService<ILogger<GdeltNewsProvider>>(),
        sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<AlphaVantageNewsProvider>(sp =>
    new AlphaVantageNewsProvider(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(AlphaVantageNewsProvider)),
        sp.GetRequiredService<ILogger<AlphaVantageNewsProvider>>(),
        sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<GdeltCloudNewsProvider>(sp =>
    new GdeltCloudNewsProvider(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(GdeltCloudNewsProvider)),
        sp.GetRequiredService<ILogger<GdeltCloudNewsProvider>>(),
        sp.GetRequiredService<IConfiguration>()));
builder.Services.AddHttpClient(nameof(MarketAuxNewsProvider), client =>
{
    client.Timeout = TimeSpan.FromSeconds(25);
});
builder.Services.AddSingleton<MarketAuxNewsProvider>(sp =>
    new MarketAuxNewsProvider(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(MarketAuxNewsProvider)),
        sp.GetRequiredService<ILogger<MarketAuxNewsProvider>>(),
        sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<INewsProviderFactory, NewsProviderFactory>();
// Range keyword retrieval for relevance expansion: same singleton instance,
// exposed through the Application port so RelevanceService never depends on
// the concrete provider.
// Expansion follows the selected source: Cloud by entity, Project only when
// "gdelt" is explicitly chosen, and no range search for other sources.
builder.Services.AddSingleton<IRangeNewsSearcher>(sp => new RoutedRangeNewsSearcher(
    sp.GetRequiredService<GdeltNewsProvider>(),
    new CloudRangeNewsSearcher(
        sp.GetRequiredService<GdeltCloudNewsProvider>(),
        sp.GetRequiredService<ILogger<CloudRangeNewsSearcher>>()),
    sp.GetRequiredService<ILogger<RoutedRangeNewsSearcher>>()));

builder.Services.AddScoped<ICompanyRepository, CompanyRepository>();
builder.Services.AddScoped<IHistoricalDataRepository, HistoricalDataRepository>();
builder.Services.AddScoped<IPriceRepository, HistoricalDataRepository>();
builder.Services.AddScoped<IFilingRepository, HistoricalDataRepository>();
builder.Services.AddScoped<INewsRepository, HistoricalDataRepository>();
builder.Services.AddScoped<IAiCacheRepository, HistoricalDataRepository>();
builder.Services.AddSingleton<ICompanyDirectorySource, JsonCompanyFileSource>();
builder.Services.AddSingleton<ICompanyDirectory, JsonCompanyDirectory>();
// One in-flight provider call per identical miss, shared across requests.
builder.Services.AddSingleton<SingleFlight>();
builder.Services.AddScoped<ITimeMachineService, TimeMachineService>();
builder.Services.AddScoped<ISimulationService, SimulationService>();
builder.Services.AddScoped<IMoveDetectionService, MoveDetectionService>();
builder.Services.AddHttpClient(nameof(FinBertSentimentAnalyzer));
builder.Services.AddScoped<IFinancialSentimentAnalyzer>(sp =>
    new FinBertSentimentAnalyzer(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(FinBertSentimentAnalyzer)),
        sp.GetRequiredService<IAiCacheRepository>(),
        sp.GetRequiredService<ILogger<FinBertSentimentAnalyzer>>(),
        sp.GetRequiredService<IConfiguration>()));
builder.Services.AddScoped<INarrativeService, NarrativeService>();
// Symbolic event layer: deterministic, offline, no provider call. The
// per-dimension contract is pure once its inputs are captured.
builder.Services.AddSingleton<IEventFamilyExtractor, LexicalEventFamilyExtractor>();
builder.Services.AddSingleton<IPerDimensionSimilarity, PerDimensionSimilarity>();
builder.Services.AddScoped<EmbeddingCache>();
builder.Services.AddScoped<IRelevanceService, RelevanceService>();
builder.Services.AddScoped<IInvestigationJobStore, InvestigationJobStore>();
// Hype registry: case library backing signal mining. Scoped like the other
// stores; registered additively (reason: Step 1 of hype-intelligence-plan).
builder.Services.AddScoped<IHypeCaseStore, HypeCaseStore>();
// Hype resemblance: cache-only cross-case vector joins (reason: Step 4 of
// hype-intelligence-plan). No fresh embedding spend, ever.
builder.Services.AddScoped<IHypeResemblanceService, HypeResemblanceService>();
// Hype briefs: opt-in grounded signal summaries (reason: Step 5 of
// hype-intelligence-plan). Fail-soft like thread briefs.
builder.Services.AddScoped<IHypeBriefService, HypeBriefService>();
// Hype vector store: Qdrant-backed resemblance index (reason: Qdrant
// integration). Singleton client inside; unavailable without Qdrant:ApiKey,
// and every consumer keeps its in-memory fallback.
builder.Services.AddSingleton<QdrantVectorStore>();
builder.Services.AddSingleton<IVectorStore>(sp => sp.GetRequiredService<QdrantVectorStore>());
builder.Services.AddSingleton<IVectorReader>(sp => sp.GetRequiredService<QdrantVectorStore>());
builder.Services.AddSingleton<IVectorWriter>(sp => sp.GetRequiredService<QdrantVectorStore>());
builder.Services.AddScoped<IHypeCaseIndexer, HypeCaseIndexer>();
// Hype filings: per-filing regulatory context ingestion (reason: Issue 3 —
// filing rows carry metadata only, so text is fetched, sized, and summarized
// before the brief pipeline ever sees it).
builder.Services.AddScoped<IHypeFilingService, HypeFilingService>();
builder.Services.AddSingleton<IInvestigationJobRunner, InvestigationJobRunner>();
// Job-table housekeeping (stale-job reaping, retention pruning) runs at
// startup and on a timer instead of inside the create request.
builder.Services.AddHostedService<InvestigationJobMaintenanceService>();
builder.Services.AddScoped<ICopilotService, CopilotService>();

// Admission control for long-lived SSE responses (configurable, never a
// product default): bounded open streams plus a short bounded queue.
var sseCapacity = int.TryParse(builder.Configuration["Sse:MaxConnections"], out var sseMax) && sseMax > 0
    ? sseMax : 64;
builder.Services.AddSingleton(new StockTimeMachine.Web.Hosting.SseConnectionGate(sseCapacity));

// Retail-discussion surface (Arctic Shift: keyless community Reddit archive).
// Best-effort per move; failures degrade to honest per-layer empty states.
builder.Services.AddHttpClient(nameof(ArcticShiftProvider), client =>
{
    client.Timeout = TimeSpan.FromSeconds(20);
    // Arctic Shift 422s requests without a User-Agent (verified live).
    client.DefaultRequestHeaders.UserAgent.ParseAdd("StockTimeMachine/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
});
builder.Services.AddSingleton<ArcticShiftProvider>(sp =>
    new ArcticShiftProvider(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(ArcticShiftProvider)),
        sp.GetRequiredService<ILogger<ArcticShiftProvider>>(),
        sp.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton<ISocialSignalProvider>(sp => sp.GetRequiredService<ArcticShiftProvider>());

// AI narrative layer (Gemini embeddings + briefs, Jina article bodies).
// Quarantined by design: every failure degrades to deterministic TF-IDF,
// and keys stay server-side (Gemini:ApiKey, Jina:ApiKey).
builder.Services.AddHttpClient(nameof(GeminiClient));
// Briefs are cached by (model, prompt version, prompt) for an hour, bounded:
// identical requests never re-spend Gemini tokens.
builder.Services.AddSingleton<IGeminiClient>(sp =>
    new CachingGeminiClient(
        new GeminiClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(GeminiClient)),
            sp.GetRequiredService<ILogger<GeminiClient>>(),
            sp.GetRequiredService<IConfiguration>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<GeminiOptions>>()),
        sp.GetRequiredService<ILogger<CachingGeminiClient>>()));
builder.Services.AddHttpClient(nameof(JinaReaderClient));
builder.Services.AddSingleton<IArticleContentClient>(sp =>
    new JinaReaderClient(
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(JinaReaderClient)),
        sp.GetRequiredService<ILogger<JinaReaderClient>>(),
        sp.GetRequiredService<IConfiguration>()));

// Finnhub: self-contained adapters (typed, factory-managed HttpClient).
// Company-profile fallback + delayed live quotes. The token stays
// server-side; browsers only ever receive data, never credentials.
builder.Services.AddHttpClient<ICompanyLookup, FinnhubCompanyLookup>();
builder.Services.AddHttpClient<IQuoteProvider, FinnhubQuoteProvider>();

var app = builder.Build();

// Plug-and-play database bootstrap (skipped in Testing): create the schema
// when missing, retrying while SQL Server finishes its own startup. Compose
// and K8s already order startup (health gates), so this is the last-resort
// net for `docker compose up` on a cold machine. After ~2 minutes of
// failure the exception propagates (fail fast — the orchestrator restarts).
if (!builder.Environment.IsEnvironment("Testing"))
{
    using (var scope = app.Services.CreateScope())
    {
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
        var timeMachineDb = scope.ServiceProvider.GetRequiredService<StockTimeMachineDbContext>();
        const int attempts = 24;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // Relational stores are versioned by migrations (the schema is
                // baselined on existing databases); non-relational test
                // providers only need the model created.
                if (timeMachineDb.Database.IsRelational())
                    await timeMachineDb.Database.MigrateAsync();
                else
                    await timeMachineDb.Database.EnsureCreatedAsync();
                // One-time (per evaluator version) signal-index backfill. The
                // signals read path uses it to bound its registry query; if it
                // fails, the path falls back to the full scan, so this is never
                // fatal to startup.
                try
                {
                    var caseStore = scope.ServiceProvider.GetRequiredService<IHypeCaseStore>();
                    var changed = await caseStore.BackfillSignalsAsync();
                    if (changed > 0)
                        logger.LogInformation("Hype signal index backfilled ({Rows} rows)", changed);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Hype signal index backfill failed; signals fall back to a full scan");
                }
                if (attempt > 1)
                    logger.LogInformation("Database became available after {Attempts} attempts", attempt);
                break;
            }
            catch (Exception ex) when (attempt < attempts)
            {
                logger.LogWarning(ex, "Database not ready (attempt {Attempt}/{Attempts}); retrying in 5s", attempt, attempts);
                await Task.Delay(TimeSpan.FromSeconds(5));
            }
        }
    }
}

// One correlation id per request, plus trace activity and request metrics.
// Registered outermost so every response (including errors) carries the id.
app.UseMiddleware<CorrelationIdMiddleware>();
// One structured completion line per request (method, path, status, elapsed),
// carrying the same correlation id.
app.UseSerilogRequestLogging();
// Behind a TLS-terminating ingress the original scheme arrives in
// X-Forwarded-Proto. Honor it only when the deployment declares a trusted
// ingress (opt-in), and only from configured proxies: the headers are
// client-spoofable if exposed.
if (builder.Configuration.GetValue("Security:ForwardedHeaders", false))
{
    app.UseForwardedHeaders(
        StockTimeMachine.Web.Networking.ForwardedHeadersSetup.Build(builder.Configuration));
}
// HSTS keeps browsers on HTTPS after the first secure visit. It only emits on
// HTTPS responses (and never for localhost); disabled in Development so local
// plain-http work is unaffected.
if (!app.Environment.IsDevelopment())
    app.UseHsts();

// Baseline browser-hardening headers on every response, including errors.
// Registered outermost so the error pipeline cannot bypass it.
app.UseMiddleware<SecurityHeadersMiddleware>();
// Reject oversized request bodies before anything buffers them.
app.UseMiddleware<RequestSizeLimitMiddleware>();
// Single error pipeline: the middleware maps domain exceptions to
// RFC 7807 ProblemDetails with the user-facing copy from the user stories.
app.UseMiddleware<ExceptionHandlingMiddleware>();
// Http logging sits outside the conditional middleware: it must record the
// status the client actually received (304), not the inner 200.
app.UseHttpLogging();
// Opt-in conditional caching for immutable GETs, registered outside response
// compression so the ETag describes the bytes actually sent.
app.UseMiddleware<ConditionalGetMiddleware>();
app.UseResponseCompression();
app.UseRouting();
app.UseCors("Frontend");
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
// Streaming admission control runs after authorization so only admitted
// callers can occupy an SSE slot.
app.UseMiddleware<SseConnectionLimitMiddleware>();

app.MapMethods("/", new[] { "GET", "HEAD" }, () => Results.Json(new { name = "Stock Time Machine API", version = "1.0", docs = "/api/timemachine/methodology" }))
    .AllowAnonymous();
app.MapGet("/health", () => Results.Ok("Healthy")).AllowAnonymous();
// Liveness: the process answers. Never touches downstream state.
app.MapGet("/health/live", () => Results.Ok(new { status = "Healthy" })).AllowAnonymous();
// Readiness: the process is up AND its data store answers. A pod that cannot
// reach the database must not receive traffic; it reports 503 until it can.
app.MapGet("/health/ready", async (StockTimeMachine.Web.Health.IDatabaseHealthProbe probe, CancellationToken ct) =>
{
    try
    {
        return await probe.CanConnectAsync(ct)
            ? Results.Ok(new { status = "Healthy", database = "reachable" })
            : Results.Json(new { status = "Unhealthy", database = "unreachable" }, statusCode: 503);
    }
    catch
    {
        return Results.Json(new { status = "Unhealthy", database = "unreachable" }, statusCode: 503);
    }
}).AllowAnonymous();
// Readiness probe (compose healthcheck, K8s readinessProbe): the process is
// up AND the cache database answers. Degraded DB => 503, never a silent
// half-ready pod behind the load balancer.
app.MapGet("/health/db", async (StockTimeMachineDbContext db) =>
{
    try
    {
        return await db.Database.CanConnectAsync()
            ? Results.Ok(new { status = "Healthy", database = "reachable" })
            : Results.Json(new { status = "Unhealthy", database = "unreachable" }, statusCode: 503);
    }
    catch
    {
        return Results.Json(new { status = "Unhealthy", database = "unreachable" }, statusCode: 503);
    }
}).AllowAnonymous();

app.MapControllers().RequireRateLimiting("api");

app.Run();

public partial class Program { }
