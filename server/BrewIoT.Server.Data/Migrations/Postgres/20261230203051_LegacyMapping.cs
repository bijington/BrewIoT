using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewIoT.Server.Data.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261230203051_LegacyMapping : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LegacyMapping",
            columns: table => new
            {
                SourceTable = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                SourceId = table.Column<int>(type: "integer", nullable: false),
                TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                SourceJson = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_LegacyMapping", x => new { x.SourceTable, x.SourceId });
            });

        migrationBuilder.CreateIndex(
            name: "IX_LegacyMapping_TargetId",
            table: "LegacyMapping",
            column: "TargetId",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "LegacyMapping");
    }
}
