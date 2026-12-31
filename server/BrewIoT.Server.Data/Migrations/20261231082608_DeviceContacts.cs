using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewIoT.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261231082608_DeviceContacts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DeviceContact",
            columns: table => new
            {
                DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                ConnectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                BootId = table.Column<Guid>(type: "TEXT", nullable: false),
                SessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                HeartbeatSequence = table.Column<long>(type: "INTEGER", nullable: false),
                PulseUtc = table.Column<long>(type: "INTEGER", nullable: false),
                Disconnected = table.Column<bool>(type: "INTEGER", nullable: false),
                StateSequence = table.Column<long>(type: "INTEGER", nullable: false),
                StateUtc = table.Column<long>(type: "INTEGER", nullable: true),
                StateEventId = table.Column<Guid>(type: "TEXT", nullable: true),
                StateJson = table.Column<string>(type: "TEXT", maxLength: 32768, nullable: true),
                ReadingSequence = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceContact", x => x.DeviceId);
                table.ForeignKey(
                    name: "FK_DeviceContact_Controller_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Controller",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DeviceContact");
    }
}
