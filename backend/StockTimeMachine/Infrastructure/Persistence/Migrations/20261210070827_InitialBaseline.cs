using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockTimeMachine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialBaseline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ArticleEmbeddings",
                columns: table => new
                {
                    ArticleId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    VectorJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CachedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArticleEmbeddings", x => x.ArticleId);
                });

            migrationBuilder.CreateTable(
                name: "ArticleRelevances",
                columns: table => new
                {
                    ArticleId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Symbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Relevant = table.Column<bool>(type: "bit", nullable: true),
                    Category = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Confidence = table.Column<double>(type: "float", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ClassifiedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Decision = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    DecisionSource = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArticleRelevances", x => new { x.ArticleId, x.Symbol });
                });

            migrationBuilder.CreateTable(
                name: "ArticleSentiments",
                columns: table => new
                {
                    ArticleId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    TextHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Pos = table.Column<double>(type: "float", nullable: false),
                    Neu = table.Column<double>(type: "float", nullable: false),
                    Neg = table.Column<double>(type: "float", nullable: false),
                    Score = table.Column<double>(type: "float", nullable: false),
                    Confidence = table.Column<double>(type: "float", nullable: false),
                    ScoredAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ArticleSentiments", x => new { x.ArticleId, x.Model });
                });

            migrationBuilder.CreateTable(
                name: "Companies",
                columns: table => new
                {
                    Symbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Cik = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Exchange = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Sector = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Industry = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Companies", x => x.Symbol);
                });

            migrationBuilder.CreateTable(
                name: "FilingSummaries",
                columns: table => new
                {
                    AccessionNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FormType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    StructuredJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Findings = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Disclosures = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ConfidenceNote = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ContentHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FilingSummaries", x => x.AccessionNumber);
                });

            migrationBuilder.CreateTable(
                name: "HypeCases",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CompanySymbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    PeakDate = table.Column<DateOnly>(type: "date", nullable: false),
                    DecisionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NewsSource = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Score = table.Column<double>(type: "float", nullable: false),
                    DailyReturnPct = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FlagsCsv = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SentimentDirection = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Completeness = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    CaseJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HypeCases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvestigationJobs",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CompanySymbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    DecisionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NewsSource = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    MovesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    NarrativesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Error = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvestigationJobs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "NewsArticles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Source = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    CompanySymbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    SentimentScore = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NewsArticles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PricePoints",
                columns: table => new
                {
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    CompanySymbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Open = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    High = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Low = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Close = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Volume = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PricePoints", x => new { x.CompanySymbol, x.Date });
                });

            migrationBuilder.CreateTable(
                name: "SecFilings",
                columns: table => new
                {
                    AccessionNumber = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FormType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    FiledAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PeriodOfReport = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Url = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    CompanySymbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SecFilings", x => x.AccessionNumber);
                });

            migrationBuilder.CreateTable(
                name: "InvestigationJobStages",
                columns: table => new
                {
                    InvestigationJobId = table.Column<string>(type: "nvarchar(64)", nullable: false),
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Stage = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    State = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Count = table.Column<int>(type: "int", nullable: true),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvestigationJobStages", x => new { x.InvestigationJobId, x.Id });
                    table.ForeignKey(
                        name: "FK_InvestigationJobStages_InvestigationJobs_InvestigationJobId",
                        column: x => x.InvestigationJobId,
                        principalTable: "InvestigationJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ArticleRelevances_Symbol_Decision",
                table: "ArticleRelevances",
                columns: new[] { "Symbol", "Decision" });

            migrationBuilder.CreateIndex(
                name: "IX_FilingSummaries_FormType",
                table: "FilingSummaries",
                column: "FormType");

            migrationBuilder.CreateIndex(
                name: "IX_HypeCases_CompanySymbol",
                table: "HypeCases",
                column: "CompanySymbol");

            migrationBuilder.CreateIndex(
                name: "IX_InvestigationJobs_Status_CreatedAtUtc",
                table: "InvestigationJobs",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_InvestigationJobs_Status_UpdatedAtUtc",
                table: "InvestigationJobs",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_NewsArticles_CompanySymbol_PublishedAt",
                table: "NewsArticles",
                columns: new[] { "CompanySymbol", "PublishedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PricePoints_CompanySymbol_Date",
                table: "PricePoints",
                columns: new[] { "CompanySymbol", "Date" });

            migrationBuilder.CreateIndex(
                name: "IX_SecFilings_CompanySymbol_FiledAt",
                table: "SecFilings",
                columns: new[] { "CompanySymbol", "FiledAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ArticleEmbeddings");

            migrationBuilder.DropTable(
                name: "ArticleRelevances");

            migrationBuilder.DropTable(
                name: "ArticleSentiments");

            migrationBuilder.DropTable(
                name: "Companies");

            migrationBuilder.DropTable(
                name: "FilingSummaries");

            migrationBuilder.DropTable(
                name: "HypeCases");

            migrationBuilder.DropTable(
                name: "InvestigationJobStages");

            migrationBuilder.DropTable(
                name: "NewsArticles");

            migrationBuilder.DropTable(
                name: "PricePoints");

            migrationBuilder.DropTable(
                name: "SecFilings");

            migrationBuilder.DropTable(
                name: "InvestigationJobs");
        }
    }
}
