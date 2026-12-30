using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewIoT.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261230203048_LegacyMapping : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "LegacyMapping",
            columns: table => new
            {
                SourceTable = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                SourceId = table.Column<int>(type: "INTEGER", nullable: false),
                TargetId = table.Column<Guid>(type: "TEXT", nullable: false),
                SourceJson = table.Column<string>(type: "TEXT", nullable: false)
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
