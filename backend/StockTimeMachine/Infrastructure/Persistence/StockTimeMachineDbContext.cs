using Microsoft.EntityFrameworkCore;

namespace StockTimeMachine;

public class StockTimeMachineDbContext : DbContext
{
    public StockTimeMachineDbContext(DbContextOptions<StockTimeMachineDbContext> options)
        : base(options)
    {
    }

    public DbSet<Company> Companies => Set<Company>();
    public DbSet<SecFiling> SecFilings => Set<SecFiling>();
    public DbSet<NewsArticle> NewsArticles => Set<NewsArticle>();
    public DbSet<ArticleEmbedding> ArticleEmbeddings => Set<ArticleEmbedding>();
    public DbSet<ArticleRelevance> ArticleRelevances => Set<ArticleRelevance>();
    public DbSet<ArticleSentiment> ArticleSentiments => Set<ArticleSentiment>();
    public DbSet<InvestigationJob> InvestigationJobs => Set<InvestigationJob>();
    // Hype registry: DbSet addition only (existing code untouched).
    // EnsureCreatedAsync at startup creates the table on existing databases.
    public DbSet<HypeCase> HypeCases => Set<HypeCase>();
    // Persisted signal index over HypeCases (case id -> fired signal id).
    public DbSet<HypeCaseSignal> HypeCaseSignals => Set<HypeCaseSignal>();
    // Filing summaries table (additive, reason: hype structured filing
    // extraction). Same EnsureCreated note as HypeCases: on long-lived
    // databases the table needs a live CREATE TABLE (see plan notes).
    public DbSet<FilingSummaryRecord> FilingSummaries => Set<FilingSummaryRecord>();
    public DbSet<PricePoint> PricePoints => Set<PricePoint>();
    // Cached benchmark closes (SPY, sector SPDR ETFs) for aftermath
    // adjustment. Provider data, keyed by symbol + trading date.
    public DbSet<BenchmarkPrice> BenchmarkPrices => Set<BenchmarkPrice>();
    public DbSet<AppUser> AppUsers => Set<AppUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InvestigationJob>(e =>
        {
            e.ToTable("InvestigationJobs");
            e.HasKey(j => j.Id);
            e.Property(j => j.Id).HasMaxLength(64);
            e.Property(j => j.CompanySymbol).HasMaxLength(10);
            e.Property(j => j.NewsSource).HasMaxLength(32);
            e.Property(j => j.Status).HasMaxLength(16);
            e.Property(j => j.RowVersion).IsRowVersion();
            e.OwnsMany(j => j.Stages, s =>
            {
                s.ToTable("InvestigationJobStages");
                s.Property(x => x.Stage).HasMaxLength(32);
                s.Property(x => x.State).HasMaxLength(16);
            });
            // Reaping and pruning filter on Status plus a timestamp.
            e.HasIndex(j => new { j.Status, j.CreatedAtUtc });
            e.HasIndex(j => new { j.Status, j.UpdatedAtUtc });
        });

        modelBuilder.Entity<Company>(e =>
        {
            e.HasKey(c => c.Symbol);
            e.Property(c => c.Symbol).HasMaxLength(10);
            e.Property(c => c.Name).HasMaxLength(200);
            e.Property(c => c.Cik).HasMaxLength(20);
            e.Property(c => c.Exchange).HasMaxLength(20);
            e.Property(c => c.Sector).HasMaxLength(100);
            e.Property(c => c.Industry).HasMaxLength(200);
        });

        modelBuilder.Entity<SecFiling>(e =>
        {
            e.HasKey(f => f.AccessionNumber);
            e.Property(f => f.AccessionNumber).HasMaxLength(30);
            e.Property(f => f.FormType).HasMaxLength(20);
            e.Property(f => f.CompanySymbol).HasMaxLength(10);
            e.Property(f => f.Url).HasMaxLength(500);
            e.Property(f => f.Summary).HasMaxLength(2000);
            e.HasIndex(f => new { f.CompanySymbol, f.FiledAt });
        });

        modelBuilder.Entity<NewsArticle>(e =>
        {
            e.HasKey(n => n.Id);
            e.Property(n => n.Id).HasMaxLength(100);
            e.Property(n => n.SourceKey).HasMaxLength(32);
            e.HasIndex(n => n.SourceKey);
            e.Property(n => n.Title).HasMaxLength(500);
            e.Property(n => n.Description).HasMaxLength(2000);
            e.Property(n => n.Source).HasMaxLength(100);
            e.Property(n => n.Url).HasMaxLength(500);
            e.Property(n => n.CompanySymbol).HasMaxLength(10);
            // Scores persist with cached rows: sentiment divergence and the
            // dispersion term read from cache, so dropping scores at the DB
            // boundary silently zeroed them (every window read "unknown").
            e.Property(n => n.SentimentScore).HasPrecision(18, 4);
            e.HasIndex(n => new { n.CompanySymbol, n.PublishedAt });
        });

        modelBuilder.Entity<ArticleEmbedding>(e =>
        {
            e.HasKey(x => x.ArticleId);
            e.Property(x => x.ArticleId).HasMaxLength(100);
            e.Property(x => x.Model).HasMaxLength(100);
        });

        modelBuilder.Entity<ArticleRelevance>(e =>
        {
            e.HasKey(x => new { x.ArticleId, x.Symbol });
            e.Property(x => x.ArticleId).HasMaxLength(100);
            e.Property(x => x.Symbol).HasMaxLength(10);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.Category).HasMaxLength(32);
            e.Property(x => x.Decision).HasMaxLength(16);
            e.Property(x => x.DecisionSource).HasMaxLength(8);
            // Uncertain-verdict reads filter by Symbol + Decision.
            e.HasIndex(x => new { x.Symbol, x.Decision });
        });

        modelBuilder.Entity<ArticleSentiment>(e =>
        {
            e.HasKey(x => new { x.ArticleId, x.Model });
            e.Property(x => x.ArticleId).HasMaxLength(100);
            e.Property(x => x.Model).HasMaxLength(100);
            e.Property(x => x.TextHash).HasMaxLength(64);
        });

        modelBuilder.Entity<AppUser>(e =>
        {
            e.ToTable("AppUsers");
            e.HasKey(u => u.Id);
            e.Property(u => u.Id).HasMaxLength(64);
            e.Property(u => u.Username).HasMaxLength(64);
            e.Property(u => u.PasswordHash).HasMaxLength(200);
            e.HasIndex(u => u.Username).IsUnique();
        });

        // Hype registry mapping (additive: no existing mapping altered).
        modelBuilder.Entity<HypeCase>(e =>
        {
            e.ToTable("HypeCases");
            e.HasKey(h => h.Id);
            e.Property(h => h.Id).HasMaxLength(64);
            e.Property(h => h.CompanySymbol).HasMaxLength(10);
            e.Property(h => h.NewsSource).HasMaxLength(32);
            e.Property(h => h.FlagsCsv).HasMaxLength(200);
            e.Property(h => h.SentimentDirection).HasMaxLength(16);
            e.Property(h => h.Completeness).HasMaxLength(16);
            e.Property(h => h.DailyReturnPct).HasPrecision(18, 4);
            e.HasIndex(h => h.CompanySymbol);
        });

        // Signal index: queried by signal id, joined back to its case.
        modelBuilder.Entity<HypeCaseSignal>(e =>
        {
            e.ToTable("HypeCaseSignals");
            e.HasKey(s => new { s.CaseId, s.SignalId });
            e.Property(s => s.CaseId).HasMaxLength(64);
            e.Property(s => s.SignalId).HasMaxLength(64);
            e.HasIndex(s => s.SignalId);
            e.HasOne<HypeCase>()
                .WithMany()
                .HasForeignKey(s => s.CaseId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // Filing summaries mapping (additive, reason: see DbSet note above).
        modelBuilder.Entity<FilingSummaryRecord>(e =>
        {
            e.ToTable("FilingSummaries");
            e.HasKey(f => f.AccessionNumber);
            e.Property(f => f.AccessionNumber).HasMaxLength(30);
            e.Property(f => f.FormType).HasMaxLength(20);
            e.Property(f => f.ConfidenceNote).HasMaxLength(200);
            e.Property(f => f.ContentHash).HasMaxLength(64);
            e.Property(f => f.Findings).HasMaxLength(2000);
            e.Property(f => f.Disclosures).HasMaxLength(2000);
            e.HasIndex(f => f.FormType);
        });

        modelBuilder.Entity<PricePoint>(e =>
        {
            e.HasKey(p => new { p.CompanySymbol, p.Date });
            e.Property(p => p.CompanySymbol).HasMaxLength(10);
            // Prices must survive SQL Server round-trips exactly; the default
            // decimal(18,2) would silently round them.
            e.Property(p => p.Open).HasPrecision(18, 4);
            e.Property(p => p.High).HasPrecision(18, 4);
            e.Property(p => p.Low).HasPrecision(18, 4);
            e.Property(p => p.Close).HasPrecision(18, 4);
            e.HasIndex(p => new { p.CompanySymbol, p.Date });
        });

        // Benchmark cache: one row per symbol + trading day. The composite key
        // is the natural upsert key; the range read is covered by it.
        modelBuilder.Entity<BenchmarkPrice>(e =>
        {
            e.ToTable("BenchmarkPrices");
            e.HasKey(p => new { p.BenchmarkSymbol, p.Date });
            e.Property(p => p.BenchmarkSymbol).HasMaxLength(10);
            e.Property(p => p.Close).HasPrecision(18, 4);
            e.HasIndex(p => new { p.BenchmarkSymbol, p.Date });
        });
    }
}
