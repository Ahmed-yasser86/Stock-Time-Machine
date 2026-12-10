using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace StockTimeMachine.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddHypeSignalIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SignalsVersion",
                table: "HypeCases",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "HypeCaseSignals",
                columns: table => new
                {
                    CaseId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SignalId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HypeCaseSignals", x => new { x.CaseId, x.SignalId });
                    table.ForeignKey(
                        name: "FK_HypeCaseSignals_HypeCases_CaseId",
                        column: x => x.CaseId,
                        principalTable: "HypeCases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_HypeCaseSignals_SignalId",
                table: "HypeCaseSignals",
                column: "SignalId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HypeCaseSignals");

            migrationBuilder.DropColumn(
                name: "SignalsVersion",
                table: "HypeCases");
        }
    }
}
