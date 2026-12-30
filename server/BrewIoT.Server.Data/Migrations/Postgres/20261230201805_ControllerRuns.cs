using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewIoT.Server.Data.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261230201805_ControllerRuns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BrewBatch",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CreatedUtc = table.Column<long>(type: "bigint", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                BatchNumber = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                BrewedUtc = table.Column<long>(type: "bigint", nullable: true),
                ActualVolumeMl = table.Column<long>(type: "bigint", nullable: true),
                ActualOriginalGravity = table.Column<int>(type: "integer", nullable: true),
                ActualFinalGravity = table.Column<int>(type: "integer", nullable: true),
                PackagedUtc = table.Column<long>(type: "bigint", nullable: true),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BrewBatch", x => x.Id);
                table.UniqueConstraint("AK_BrewBatch_Id_RecipeVersionId", x => new { x.Id, x.RecipeVersionId });
                table.ForeignKey(
                    name: "FK_BrewBatch_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "Controller",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Platform = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                CapabilitiesJson = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: false),
                FirmwareVersion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ProtocolVersion = table.Column<int>(type: "integer", nullable: false),
                LastSeenUtc = table.Column<long>(type: "bigint", nullable: true),
                ArchivedUtc = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Controller", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "BatchMeasurement",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                RecordedUtc = table.Column<long>(type: "bigint", nullable: false),
                Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Value = table.Column<long>(type: "bigint", nullable: false),
                Unit = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BatchMeasurement", x => x.Id);
                table.ForeignKey(
                    name: "FK_BatchMeasurement_BrewBatch_BatchId",
                    column: x => x.BatchId,
                    principalTable: "BrewBatch",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DevicePolicy",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                RevisionNumber = table.Column<int>(type: "integer", nullable: false),
                LossMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                LossTimeoutSeconds = table.Column<long>(type: "bigint", nullable: false),
                ContinueMaxOfflineSeconds = table.Column<long>(type: "bigint", nullable: true),
                CreatedUtc = table.Column<long>(type: "bigint", nullable: false),
                AcknowledgedUtc = table.Column<long>(type: "bigint", nullable: true),
                ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DevicePolicy", x => x.Id);
                table.UniqueConstraint("AK_DevicePolicy_DeviceId_RevisionNumber", x => new { x.DeviceId, x.RevisionNumber });
                table.CheckConstraint("CK_LossPolicy", "\"RevisionNumber\" > 0 AND \"LossTimeoutSeconds\" > 0 AND (\"ContinueMaxOfflineSeconds\" IS NULL OR (\"LossMode\" = 'Continue' AND \"ContinueMaxOfflineSeconds\" > 0))");
                table.ForeignKey(
                    name: "FK_DevicePolicy_Controller_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Controller",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ControllerJob",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                ExecutionSnapshotJson = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: false),
                DevicePolicyRevision = table.Column<int>(type: "integer", nullable: false),
                RequestedState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ReportedState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                CreatedUtc = table.Column<long>(type: "bigint", nullable: false),
                ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false),
                AcceptedUtc = table.Column<long>(type: "bigint", nullable: true),
                StartedUtc = table.Column<long>(type: "bigint", nullable: true),
                FinishedUtc = table.Column<long>(type: "bigint", nullable: true),
                TerminalReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ControllerJob", x => x.Id);
                table.UniqueConstraint("AK_ControllerJob_Id_DeviceId", x => new { x.Id, x.DeviceId });
                table.UniqueConstraint("AK_ControllerJob_Id_DeviceId_BatchId", x => new { x.Id, x.DeviceId, x.BatchId });
                table.UniqueConstraint("AK_ControllerJob_Id_RecipeVersionId", x => new { x.Id, x.RecipeVersionId });
                table.ForeignKey(
                    name: "FK_ControllerJob_BrewBatch_BatchId_RecipeVersionId",
                    columns: x => new { x.BatchId, x.RecipeVersionId },
                    principalTable: "BrewBatch",
                    principalColumns: new[] { "Id", "RecipeVersionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ControllerJob_DevicePolicy_DeviceId_DevicePolicyRevision",
                    columns: x => new { x.DeviceId, x.DevicePolicyRevision },
                    principalTable: "DevicePolicy",
                    principalColumns: new[] { "DeviceId", "RevisionNumber" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ControllerJob_FermentationProfile_RecipeVersionId_ProfileId",
                    columns: x => new { x.RecipeVersionId, x.ProfileId },
                    principalTable: "FermentationProfile",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ActiveDeviceJob",
            columns: table => new
            {
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                JobId = table.Column<Guid>(type: "uuid", nullable: false),
                BatchId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ActiveDeviceJob", x => x.DeviceId);
                table.ForeignKey(
                    name: "FK_ActiveDeviceJob_ControllerJob_JobId_DeviceId_BatchId",
                    columns: x => new { x.JobId, x.DeviceId, x.BatchId },
                    principalTable: "ControllerJob",
                    principalColumns: new[] { "Id", "DeviceId", "BatchId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ActiveDeviceJob_Controller_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Controller",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "JobEvent",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                JobId = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                BootId = table.Column<Guid>(type: "uuid", nullable: false),
                EventSequence = table.Column<long>(type: "bigint", nullable: false),
                EventType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                OccurredUtc = table.Column<long>(type: "bigint", nullable: false),
                ReceivedUtc = table.Column<long>(type: "bigint", nullable: false),
                PayloadJson = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JobEvent", x => x.Id);
                table.CheckConstraint("CK_Event", "\"EventSequence\" >= 0");
                table.ForeignKey(
                    name: "FK_JobEvent_ControllerJob_JobId_DeviceId",
                    columns: x => new { x.JobId, x.DeviceId },
                    principalTable: "ControllerJob",
                    principalColumns: new[] { "Id", "DeviceId" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OutboxCommand",
            columns: table => new
            {
                CommandId = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                JobId = table.Column<Guid>(type: "uuid", nullable: true),
                Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                PayloadJson = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: false),
                CreatedUtc = table.Column<long>(type: "bigint", nullable: false),
                ExpiresUtc = table.Column<long>(type: "bigint", nullable: false),
                LastAttemptUtc = table.Column<long>(type: "bigint", nullable: true),
                Attempts = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                AcknowledgedUtc = table.Column<long>(type: "bigint", nullable: true),
                RejectionReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OutboxCommand", x => x.CommandId);
                table.CheckConstraint("CK_Command", "\"Attempts\" >= 0 AND \"ExpiresUtc\" > \"CreatedUtc\"");
                table.ForeignKey(
                    name: "FK_OutboxCommand_ControllerJob_JobId_DeviceId",
                    columns: x => new { x.JobId, x.DeviceId },
                    principalTable: "ControllerJob",
                    principalColumns: new[] { "Id", "DeviceId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_OutboxCommand_Controller_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Controller",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RunStage",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                JobId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                Order = table.Column<int>(type: "integer", nullable: false),
                SourceStepId = table.Column<Guid>(type: "uuid", nullable: false),
                SnapshotJson = table.Column<string>(type: "character varying(32768)", maxLength: 32768, nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                StartedUtc = table.Column<long>(type: "bigint", nullable: true),
                CompletedUtc = table.Column<long>(type: "bigint", nullable: true),
                AccumulatedHoldSeconds = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RunStage", x => x.Id);
                table.UniqueConstraint("AK_RunStage_JobId_Id", x => new { x.JobId, x.Id });
                table.CheckConstraint("CK_RunStage", "\"Order\" > 0 AND \"AccumulatedHoldSeconds\" >= 0");
                table.ForeignKey(
                    name: "FK_RunStage_ControllerJob_JobId_RecipeVersionId",
                    columns: x => new { x.JobId, x.RecipeVersionId },
                    principalTable: "ControllerJob",
                    principalColumns: new[] { "Id", "RecipeVersionId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RunStage_FermentationStep_RecipeVersionId_SourceStepId",
                    columns: x => new { x.RecipeVersionId, x.SourceStepId },
                    principalTable: "FermentationStep",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ControllerReading",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                DeviceId = table.Column<Guid>(type: "uuid", nullable: false),
                BootId = table.Column<Guid>(type: "uuid", nullable: false),
                Sequence = table.Column<long>(type: "bigint", nullable: false),
                SampledUtc = table.Column<long>(type: "bigint", nullable: false),
                ReceivedUtc = table.Column<long>(type: "bigint", nullable: false),
                LiquidC = table.Column<int>(type: "integer", nullable: true),
                AmbientC = table.Column<int>(type: "integer", nullable: true),
                TargetC = table.Column<int>(type: "integer", nullable: true),
                HeatingOutput = table.Column<int>(type: "integer", nullable: false),
                CoolingOutput = table.Column<int>(type: "integer", nullable: false),
                JobId = table.Column<Guid>(type: "uuid", nullable: true),
                StageId = table.Column<Guid>(type: "uuid", nullable: true),
                FaultFlags = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ControllerReading", x => x.Id);
                table.CheckConstraint("CK_Reading", "\"Sequence\" >= 0 AND (\"StageId\" IS NULL OR \"JobId\" IS NOT NULL) AND \"HeatingOutput\" BETWEEN 0 AND 10000 AND \"CoolingOutput\" BETWEEN 0 AND 10000");
                table.ForeignKey(
                    name: "FK_ControllerReading_ControllerJob_JobId_DeviceId",
                    columns: x => new { x.JobId, x.DeviceId },
                    principalTable: "ControllerJob",
                    principalColumns: new[] { "Id", "DeviceId" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ControllerReading_Controller_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Controller",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_ControllerReading_RunStage_JobId_StageId",
                    columns: x => new { x.JobId, x.StageId },
                    principalTable: "RunStage",
                    principalColumns: new[] { "JobId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ActiveDeviceJob_BatchId",
            table: "ActiveDeviceJob",
            column: "BatchId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ActiveDeviceJob_JobId",
            table: "ActiveDeviceJob",
            column: "JobId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ActiveDeviceJob_JobId_DeviceId_BatchId",
            table: "ActiveDeviceJob",
            columns: new[] { "JobId", "DeviceId", "BatchId" });

        migrationBuilder.CreateIndex(
            name: "IX_BatchMeasurement_BatchId_RecordedUtc",
            table: "BatchMeasurement",
            columns: new[] { "BatchId", "RecordedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_BrewBatch_RecipeVersionId_CreatedUtc",
            table: "BrewBatch",
            columns: new[] { "RecipeVersionId", "CreatedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Controller_ArchivedUtc",
            table: "Controller",
            column: "ArchivedUtc");

        migrationBuilder.CreateIndex(
            name: "IX_ControllerJob_BatchId_CreatedUtc",
            table: "ControllerJob",
            columns: new[] { "BatchId", "CreatedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerJob_BatchId_RecipeVersionId",
            table: "ControllerJob",
            columns: new[] { "BatchId", "RecipeVersionId" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerJob_DeviceId_CreatedUtc",
            table: "ControllerJob",
            columns: new[] { "DeviceId", "CreatedUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerJob_DeviceId_DevicePolicyRevision",
            table: "ControllerJob",
            columns: new[] { "DeviceId", "DevicePolicyRevision" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerJob_RecipeVersionId_ProfileId",
            table: "ControllerJob",
            columns: new[] { "RecipeVersionId", "ProfileId" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerReading_DeviceId_BootId_Sequence",
            table: "ControllerReading",
            columns: new[] { "DeviceId", "BootId", "Sequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_ControllerReading_DeviceId_SampledUtc",
            table: "ControllerReading",
            columns: new[] { "DeviceId", "SampledUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerReading_JobId_DeviceId",
            table: "ControllerReading",
            columns: new[] { "JobId", "DeviceId" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerReading_JobId_SampledUtc",
            table: "ControllerReading",
            columns: new[] { "JobId", "SampledUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_ControllerReading_JobId_StageId",
            table: "ControllerReading",
            columns: new[] { "JobId", "StageId" });

        migrationBuilder.CreateIndex(
            name: "IX_JobEvent_DeviceId_BootId_EventSequence",
            table: "JobEvent",
            columns: new[] { "DeviceId", "BootId", "EventSequence" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_JobEvent_JobId_DeviceId",
            table: "JobEvent",
            columns: new[] { "JobId", "DeviceId" });

        migrationBuilder.CreateIndex(
            name: "IX_JobEvent_JobId_OccurredUtc",
            table: "JobEvent",
            columns: new[] { "JobId", "OccurredUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_OutboxCommand_DeviceId",
            table: "OutboxCommand",
            column: "DeviceId");

        migrationBuilder.CreateIndex(
            name: "IX_OutboxCommand_JobId_DeviceId",
            table: "OutboxCommand",
            columns: new[] { "JobId", "DeviceId" });

        migrationBuilder.CreateIndex(
            name: "IX_OutboxCommand_Status_ExpiresUtc",
            table: "OutboxCommand",
            columns: new[] { "Status", "ExpiresUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_RunStage_JobId_Order",
            table: "RunStage",
            columns: new[] { "JobId", "Order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RunStage_JobId_RecipeVersionId",
            table: "RunStage",
            columns: new[] { "JobId", "RecipeVersionId" });

        migrationBuilder.CreateIndex(
            name: "IX_RunStage_RecipeVersionId_SourceStepId",
            table: "RunStage",
            columns: new[] { "RecipeVersionId", "SourceStepId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ActiveDeviceJob");

        migrationBuilder.DropTable(
            name: "BatchMeasurement");

        migrationBuilder.DropTable(
            name: "ControllerReading");

        migrationBuilder.DropTable(
            name: "JobEvent");

        migrationBuilder.DropTable(
            name: "OutboxCommand");

        migrationBuilder.DropTable(
            name: "RunStage");

        migrationBuilder.DropTable(
            name: "ControllerJob");

        migrationBuilder.DropTable(
            name: "BrewBatch");

        migrationBuilder.DropTable(
            name: "DevicePolicy");

        migrationBuilder.DropTable(
            name: "Controller");
    }
}
