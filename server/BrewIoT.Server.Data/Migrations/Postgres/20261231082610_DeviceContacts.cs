using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewIoT.Server.Data.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261231082610_DeviceContacts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DeviceContact",
            columns: table => new
            {
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                BootId = table.Column<Guid>(type: "uuid", nullable: false),
                SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                HeartbeatSequence = table.Column<long>(type: "bigint", nullable: false),
                PulseUtc = table.Column<long>(type: "bigint", nullable: false),
                Disconnected = table.Column<bool>(type: "boolean", nullable: false),
                StateSequence = table.Column<long>(type: "bigint", nullable: false),
                StateUtc = table.Column<long>(type: "bigint", nullable: true),
                StateEventId = table.Column<Guid>(type: "uuid", nullable: true),
                StateJson = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: true),
                ReadingSequence = table.Column<long>(type: "bigint", nullable: false)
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
