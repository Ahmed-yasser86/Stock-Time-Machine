using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockTimeMachine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddNewsSourceKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceKey",
                table: "NewsArticles",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_NewsArticles_SourceKey",
                table: "NewsArticles",
                column: "SourceKey");

            // Existing rows carry only the provider label: derive the key with
            // the same precedence as NewsSources.KeyFor (Cloud before GDELT).
            migrationBuilder.Sql(@"
UPDATE [NewsArticles] SET [SourceKey] = CASE
    WHEN [Source] LIKE N'%GDELT Cloud%' THEN N'gdelt-cloud'
    WHEN [Source] LIKE N'%Alpha Vantage%' THEN N'alphavantage'
    WHEN [Source] LIKE N'%MarketAux%' THEN N'marketaux'
    WHEN [Source] LIKE N'%GDELT%' THEN N'gdelt'
    ELSE N'other' END
WHERE [SourceKey] = N'';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_NewsArticles_SourceKey",
                table: "NewsArticles");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "NewsArticles");
        }
    }
}
