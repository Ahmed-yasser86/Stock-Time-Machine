using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using StockTimeMachine;
using StockTimeMachine.Web.Controllers;

namespace StockTimeMachine.Tests;

// Reconnect contract for the persisted investigation stream: a client that
// detaches and reattaches to the same job id must receive the complete stage
// history from the beginning and then the final payload events. Nothing is
// acknowledged, so nothing may be skipped on the second attach.
public class InvestigationStreamReconnectTests
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private sealed record StreamEvent(string Name, string Data);

    private sealed class Harness
    {
        private readonly string _dbName = Guid.NewGuid().ToString();

        public StockTimeMachineDbContext NewDb() => new(
            new DbContextOptionsBuilder<StockTimeMachineDbContext>()
                .UseInMemoryDatabase(_dbName).Options);

        public InvestigationJobStore Store =>
            new(new DelegateDbContextFactory<StockTimeMachineDbContext>(NewDb),
                NullLogger<InvestigationJobStore>.Instance);

        public MovesController Controller()
        {
            var runner = new Mock<IInvestigationJobRunner>();
            runner.SetupGet(r => r.Timeout).Returns(TimeSpan.FromMinutes(60));
            return new MovesController(
                new Mock<IMoveDetectionService>().Object,
                new Mock<INarrativeService>().Object,
                new Mock<IRelevanceService>().Object,
                new StubCompanyDirectory(new CompanyInfo("TSLA", "Tesla, Inc.", "0001318605", "NASDAQ", "Consumer Discretionary", "Automobiles")),
                new FixedNewsProviderFactory(new Mock<INewsProvider>().Object),
                Store,
                runner.Object,
                NullLogger<MovesController>.Instance);
        }

        public async Task SeedCompletedJobAsync(string id)
        {
            var window = new MovesWindow
            {
                CompanySymbol = "TSLA",
                DecisionDate = new DateOnly(2020, 2, 20),
                NewsSource = NewsSources.Gdelt,
                Summary = new WindowSummary { TradingDays = 100, SufficientHistory = true },
                KeyMoves = new List<KeyMove>
                {
                    new() { Date = new DateOnly(2020, 2, 19), Close = 100m, DailyReturnPct = 1m },
                },
            };
            var topics = new NarrativeTopicsResult
            {
                CompanySymbol = "TSLA",
                AsOfDate = new DateOnly(2020, 2, 20),
                NewsSource = NewsSources.Gdelt,
                ArticlesConsidered = 1,
                Topics = new List<TopicCluster>
                {
                    new() { LabelTerms = new List<string> { "alpha" }, ArticleIds = new List<string> { "a1" }, RepresentativeTitle = "T" },
                },
            };
            using var db = NewDb();
            db.InvestigationJobs.Add(new InvestigationJob
            {
                Id = id,
                CompanySymbol = "TSLA",
                DecisionDate = new DateOnly(2020, 2, 20),
                NewsSource = NewsSources.Gdelt,
                Status = JobStatuses.Complete,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow,
                MovesJson = JsonSerializer.Serialize(window, WebJson),
                NarrativesJson = JsonSerializer.Serialize(topics, WebJson),
                Stages =
                {
                    new JobStage { Stage = "detecting", State = "complete", Detail = "1 move", Count = 1 },
                    new JobStage { Stage = "clustering", State = "complete", Detail = "1 thread", Count = 1 },
                },
            });
            await db.SaveChangesAsync();
        }

        public async Task<List<StreamEvent>> AttachAsync(string id)
        {
            var controller = Controller();
            var body = new MemoryStream();
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            };
            controller.HttpContext.Response.Body = body;

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await controller.StreamJob(id, cts.Token);

            return Parse(Encoding.UTF8.GetString(body.ToArray()));
        }

        private static List<StreamEvent> Parse(string payload)
        {
            var events = new List<StreamEvent>();
            foreach (var block in payload.Split("\n\n", StringSplitOptions.RemoveEmptyEntries))
            {
                string? name = null;
                var data = new StringBuilder();
                foreach (var line in block.Split('\n'))
                {
                    if (line.StartsWith("event: ", StringComparison.Ordinal))
                        name = line["event: ".Length..];
                    else if (line.StartsWith("data: ", StringComparison.Ordinal))
                        data.Append(line["data: ".Length..]);
                }
                if (name is not null)
                    events.Add(new StreamEvent(name, data.ToString()));
            }
            return events;
        }
    }

    [Fact]
    public async Task StreamJob_Reattach_ReplaysFullHistoryThenFinals_EveryTime()
    {
        var h = new Harness();
        await h.SeedCompletedJobAsync("job-reconnect");

        var first = await h.AttachAsync("job-reconnect");
        var second = await h.AttachAsync("job-reconnect");

        foreach (var stream in new[] { first, second })
        {
            Assert.Equal(new[] { "stage", "stage", "moves", "narratives" }, stream.Select(e => e.Name));

            using var firstStage = JsonDocument.Parse(stream[0].Data);
            Assert.Equal("detecting", firstStage.RootElement.GetProperty("stage").GetString());
            using var secondStage = JsonDocument.Parse(stream[1].Data);
            Assert.Equal("clustering", secondStage.RootElement.GetProperty("stage").GetString());

            using var moves = JsonDocument.Parse(stream[2].Data);
            Assert.Equal("TSLA", moves.RootElement.GetProperty("company").GetProperty("symbol").GetString());
            Assert.Equal("2020-02-20", moves.RootElement.GetProperty("decisionDate").GetString());

            using var narratives = JsonDocument.Parse(stream[3].Data);
            Assert.Equal("TSLA", narratives.RootElement.GetProperty("company").GetProperty("symbol").GetString());
            Assert.Equal(1, narratives.RootElement.GetProperty("topics").GetArrayLength());
        }
    }

    [Fact]
    public async Task StreamJob_UnknownId_EmitsOneErrorEvent()
    {
        var h = new Harness();

        var events = await h.AttachAsync("missing-job");

        var single = Assert.Single(events);
        Assert.Equal("error", single.Name);
        using var error = JsonDocument.Parse(single.Data);
        Assert.Contains("Unknown investigation", error.RootElement.GetProperty("detail").GetString());
    }
}
