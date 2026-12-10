using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockTimeMachine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RepairMissingIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The live database predates these model indexes (the schema was
            // created once with EnsureCreated). Guarded so a re-run is a no-op.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ArticleRelevances_Symbol_Decision')
                    CREATE INDEX [IX_ArticleRelevances_Symbol_Decision] ON [ArticleRelevances] ([Symbol], [Decision]);
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_InvestigationJobs_Status_CreatedAtUtc')
                    CREATE INDEX [IX_InvestigationJobs_Status_CreatedAtUtc] ON [InvestigationJobs] ([Status], [CreatedAtUtc]);
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_InvestigationJobs_Status_UpdatedAtUtc')
                    CREATE INDEX [IX_InvestigationJobs_Status_UpdatedAtUtc] ON [InvestigationJobs] ([Status], [UpdatedAtUtc]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ArticleRelevances_Symbol_Decision')
                    DROP INDEX [IX_ArticleRelevances_Symbol_Decision] ON [ArticleRelevances];
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_InvestigationJobs_Status_CreatedAtUtc')
                    DROP INDEX [IX_InvestigationJobs_Status_CreatedAtUtc] ON [InvestigationJobs];
                IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_InvestigationJobs_Status_UpdatedAtUtc')
                    DROP INDEX [IX_InvestigationJobs_Status_UpdatedAtUtc] ON [InvestigationJobs];
                """);
        }
    }
}
