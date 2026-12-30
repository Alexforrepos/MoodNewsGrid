using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MoodNewsGrid.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PersistentLlmDailyQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LlmDailyUsage",
                columns: table => new
                {
                    UtcDay = table.Column<DateOnly>(type: "date", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmDailyUsage", x => x.UtcDay);
                    table.CheckConstraint("CK_LlmDailyUsage_Attempts", "\"Attempts\" >= 0");
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LlmDailyUsage");
        }
    }
}
