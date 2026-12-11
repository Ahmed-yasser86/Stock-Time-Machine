using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockTimeMachine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddBenchmarkPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BenchmarkPrices",
                columns: table => new
                {
                    BenchmarkSymbol = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Close = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BenchmarkPrices", x => new { x.BenchmarkSymbol, x.Date });
                });

            migrationBuilder.CreateIndex(
                name: "IX_BenchmarkPrices_BenchmarkSymbol_Date",
                table: "BenchmarkPrices",
                columns: new[] { "BenchmarkSymbol", "Date" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BenchmarkPrices");
        }
    }
}
