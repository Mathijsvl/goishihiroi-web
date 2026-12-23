using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GoishiHiroi.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlayEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Pack = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    Level = table.Column<int>(type: "int", nullable: true),
                    Moves = table.Column<int>(type: "int", nullable: true),
                    ElapsedMs = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlayEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlayEvents_At",
                table: "PlayEvents",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_PlayEvents_Pack_Level_Kind",
                table: "PlayEvents",
                columns: new[] { "Pack", "Level", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_PlayEvents_PlayerId",
                table: "PlayEvents",
                column: "PlayerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlayEvents");
        }
    }
}
