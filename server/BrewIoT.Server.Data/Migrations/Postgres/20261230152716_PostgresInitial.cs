using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace BrewIoT.Server.Data.Migrations.Postgres;

/// <inheritdoc />
public partial class _20261230152716_PostgresInitial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BeerRecipes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                CreatedUtc = table.Column<long>(type: "bigint", nullable: false),
                UpdatedUtc = table.Column<long>(type: "bigint", nullable: false),
                ArchivedUtc = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BeerRecipes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Devices",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Name = table.Column<string>(type: "text", nullable: false),
                DeviceType = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Devices", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Recipes",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Version = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Recipes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RecipeVersions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeId = table.Column<Guid>(type: "uuid", nullable: false),
                RevisionNumber = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                RecipeType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                StyleName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                StyleGuide = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                StyleCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Author = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                CreatedUtc = table.Column<long>(type: "bigint", nullable: false),
                PublishedUtc = table.Column<long>(type: "bigint", nullable: true),
                BatchVolumeMl = table.Column<long>(type: "bigint", nullable: true),
                BoilVolumeMl = table.Column<long>(type: "bigint", nullable: true),
                BoilDurationSeconds = table.Column<long>(type: "bigint", nullable: true),
                MashEfficiencyPercent = table.Column<long>(type: "bigint", nullable: true),
                BrewhouseEfficiencyPercent = table.Column<long>(type: "bigint", nullable: true),
                TargetOriginalGravity = table.Column<int>(type: "integer", nullable: true),
                TargetFinalGravity = table.Column<int>(type: "integer", nullable: true),
                TargetAbvPercent = table.Column<long>(type: "bigint", nullable: true),
                TargetIbu = table.Column<long>(type: "bigint", nullable: true),
                TargetColourEbc = table.Column<long>(type: "bigint", nullable: true),
                CarbonationVolumesCo2 = table.Column<long>(type: "bigint", nullable: true),
                TargetMashPh = table.Column<long>(type: "bigint", nullable: true),
                ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeVersions", x => x.Id);
                table.CheckConstraint("CK_Publication", "(\"Status\" = 'Draft' AND \"PublishedUtc\" IS NULL) OR (\"Status\" = 'Published' AND \"PublishedUtc\" IS NOT NULL)");
                table.CheckConstraint("CK_Revision", "\"RevisionNumber\" > 0");
                table.ForeignKey(
                    name: "FK_RecipeVersions_BeerRecipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "BeerRecipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "DeviceReadings",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                LiquidTemperature = table.Column<double>(type: "double precision", nullable: false),
                AmbientTemperature = table.Column<double>(type: "double precision", nullable: false),
                TargetTemperature = table.Column<double>(type: "double precision", nullable: false),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                DeviceId = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DeviceReadings", x => x.Id);
                table.ForeignKey(
                    name: "FK_DeviceReadings_Devices_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Devices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "Jobs",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                DeviceId = table.Column<int>(type: "integer", nullable: false),
                RecipeId = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Jobs", x => x.Id);
                table.ForeignKey(
                    name: "FK_Jobs_Devices_DeviceId",
                    column: x => x.DeviceId,
                    principalTable: "Devices",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_Jobs_Recipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "Recipes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "RecipeSteps",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Name = table.Column<string>(type: "text", nullable: false),
                RecipeId = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeSteps", x => x.Id);
                table.ForeignKey(
                    name: "FK_RecipeSteps_Recipes_RecipeId",
                    column: x => x.RecipeId,
                    principalTable: "Recipes",
                    principalColumn: "Id");
            });

        migrationBuilder.CreateTable(
            name: "FermentationProfile",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FermentationProfile", x => x.Id);
                table.UniqueConstraint("AK_FermentationProfile_RecipeVersionId_Id", x => new { x.RecipeVersionId, x.Id });
                table.ForeignKey(
                    name: "FK_FermentationProfile_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeProcessStep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Order = table.Column<int>(type: "integer", nullable: false),
                Phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Instructions = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                TargetC = table.Column<int>(type: "integer", nullable: true),
                DurationSeconds = table.Column<long>(type: "bigint", nullable: true),
                VolumeMl = table.Column<long>(type: "bigint", nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeProcessStep", x => x.Id);
                table.UniqueConstraint("AK_RecipeProcessStep_RecipeVersionId_Id", x => new { x.RecipeVersionId, x.Id });
                table.CheckConstraint("CK_ProcessOrder", "\"Order\" > 0");
                table.ForeignKey(
                    name: "FK_RecipeProcessStep_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "TargetWaterProfile",
            columns: table => new
            {
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                CalciumMgPerL = table.Column<long>(type: "bigint", nullable: true),
                MagnesiumMgPerL = table.Column<long>(type: "bigint", nullable: true),
                SodiumMgPerL = table.Column<long>(type: "bigint", nullable: true),
                ChlorideMgPerL = table.Column<long>(type: "bigint", nullable: true),
                SulfateMgPerL = table.Column<long>(type: "bigint", nullable: true),
                BicarbonateMgPerL = table.Column<long>(type: "bigint", nullable: true),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TargetWaterProfile", x => x.RecipeVersionId);
                table.ForeignKey(
                    name: "FK_TargetWaterProfile_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "JobStages",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                JobId = table.Column<int>(type: "integer", nullable: false),
                RecipeStepId = table.Column<int>(type: "integer", nullable: false),
                StartTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                EndTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_JobStages", x => x.Id);
                table.ForeignKey(
                    name: "FK_JobStages_Jobs_JobId",
                    column: x => x.JobId,
                    principalTable: "Jobs",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_JobStages_RecipeSteps_RecipeStepId",
                    column: x => x.RecipeStepId,
                    principalTable: "RecipeSteps",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "FermentationStep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Order = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Phase = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                TargetC = table.Column<int>(type: "integer", nullable: false),
                DurationSeconds = table.Column<long>(type: "bigint", nullable: false),
                ToleranceC = table.Column<int>(type: "integer", nullable: false),
                ControlMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                TimingMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                StabilisationSeconds = table.Column<long>(type: "bigint", nullable: false),
                ReachTimeoutSeconds = table.Column<long>(type: "bigint", nullable: true),
                ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FermentationStep", x => x.Id);
                table.UniqueConstraint("AK_FermentationStep_RecipeVersionId_Id", x => new { x.RecipeVersionId, x.Id });
                table.CheckConstraint("CK_Step", "\"Order\" > 0 AND \"DurationSeconds\" > 0 AND \"ToleranceC\" > 0");
                table.ForeignKey(
                    name: "FK_FermentationStep_FermentationProfile_RecipeVersionId_Profil~",
                    columns: x => new { x.RecipeVersionId, x.ProfileId },
                    principalTable: "FermentationProfile",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeIngredient",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                Order = table.Column<int>(type: "integer", nullable: false),
                Category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Supplier = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                ProductCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                AdditionStage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                AdditionTimingSeconds = table.Column<long>(type: "bigint", nullable: true),
                TimingReference = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                ProcessStepId = table.Column<Guid>(type: "uuid", nullable: true),
                FermentationStepId = table.Column<Guid>(type: "uuid", nullable: true),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeIngredient", x => x.Id);
                table.UniqueConstraint("AK_RecipeIngredient_RecipeVersionId_Id", x => new { x.RecipeVersionId, x.Id });
                table.CheckConstraint("CK_IngredientLink", "\"ProcessStepId\" IS NULL OR \"FermentationStepId\" IS NULL");
                table.CheckConstraint("CK_IngredientOrder", "\"Order\" > 0");
                table.ForeignKey(
                    name: "FK_RecipeIngredient_FermentationStep_RecipeVersionId_Fermentat~",
                    columns: x => new { x.RecipeVersionId, x.FermentationStepId },
                    principalTable: "FermentationStep",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecipeIngredient_RecipeProcessStep_RecipeVersionId_ProcessS~",
                    columns: x => new { x.RecipeVersionId, x.ProcessStepId },
                    principalTable: "RecipeProcessStep",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecipeIngredient_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "FermentableDetail",
            columns: table => new
            {
                IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                MassGrams = table.Column<long>(type: "bigint", nullable: false),
                Type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                ColourEbc = table.Column<long>(type: "bigint", nullable: true),
                ExtractPotentialPercent = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FermentableDetail", x => x.IngredientId);
                table.ForeignKey(
                    name: "FK_FermentableDetail_RecipeIngredient_IngredientId",
                    column: x => x.IngredientId,
                    principalTable: "RecipeIngredient",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "HopDetail",
            columns: table => new
            {
                IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                MassGrams = table.Column<long>(type: "bigint", nullable: false),
                Form = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                AlphaAcidPercent = table.Column<long>(type: "bigint", nullable: true),
                DryHopContactSeconds = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_HopDetail", x => x.IngredientId);
                table.ForeignKey(
                    name: "FK_HopDetail_RecipeIngredient_IngredientId",
                    column: x => x.IngredientId,
                    principalTable: "RecipeIngredient",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "OtherIngredientDetail",
            columns: table => new
            {
                IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                Quantity = table.Column<long>(type: "bigint", nullable: false),
                Unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                Purpose = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_OtherIngredientDetail", x => x.IngredientId);
                table.ForeignKey(
                    name: "FK_OtherIngredientDetail_RecipeIngredient_IngredientId",
                    column: x => x.IngredientId,
                    principalTable: "RecipeIngredient",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "PackagingPlan",
            columns: table => new
            {
                RecipeVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                Method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                PackagedVolumeMl = table.Column<long>(type: "bigint", nullable: true),
                TargetCarbonationVolumesCo2 = table.Column<long>(type: "bigint", nullable: true),
                PrimingIngredientId = table.Column<Guid>(type: "uuid", nullable: true),
                ConditioningTemperatureC = table.Column<int>(type: "integer", nullable: true),
                ConditioningDurationSeconds = table.Column<long>(type: "bigint", nullable: true),
                Notes = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PackagingPlan", x => x.RecipeVersionId);
                table.ForeignKey(
                    name: "FK_PackagingPlan_RecipeIngredient_RecipeVersionId_PrimingIngre~",
                    columns: x => new { x.RecipeVersionId, x.PrimingIngredientId },
                    principalTable: "RecipeIngredient",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_PackagingPlan_RecipeVersions_RecipeVersionId",
                    column: x => x.RecipeVersionId,
                    principalTable: "RecipeVersions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "WaterDetail",
            columns: table => new
            {
                IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                VolumeMl = table.Column<long>(type: "bigint", nullable: false),
                SourceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                CalciumMgPerL = table.Column<long>(type: "bigint", nullable: true),
                MagnesiumMgPerL = table.Column<long>(type: "bigint", nullable: true),
                SodiumMgPerL = table.Column<long>(type: "bigint", nullable: true),
                ChlorideMgPerL = table.Column<long>(type: "bigint", nullable: true),
                SulfateMgPerL = table.Column<long>(type: "bigint", nullable: true),
                BicarbonateMgPerL = table.Column<long>(type: "bigint", nullable: true),
                Ph = table.Column<long>(type: "bigint", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_WaterDetail", x => x.IngredientId);
                table.ForeignKey(
                    name: "FK_WaterDetail_RecipeIngredient_IngredientId",
                    column: x => x.IngredientId,
                    principalTable: "RecipeIngredient",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "YeastDetail",
            columns: table => new
            {
                IngredientId = table.Column<Guid>(type: "uuid", nullable: false),
                Strain = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Manufacturer = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                Form = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                Quantity = table.Column<long>(type: "bigint", nullable: false),
                QuantityUnit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                AttenuationPercent = table.Column<long>(type: "bigint", nullable: true),
                RecommendedMinC = table.Column<int>(type: "integer", nullable: true),
                RecommendedMaxC = table.Column<int>(type: "integer", nullable: true),
                PitchTemperatureC = table.Column<int>(type: "integer", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_YeastDetail", x => x.IngredientId);
                table.ForeignKey(
                    name: "FK_YeastDetail_RecipeIngredient_IngredientId",
                    column: x => x.IngredientId,
                    principalTable: "RecipeIngredient",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DeviceReadings_DeviceId",
            table: "DeviceReadings",
            column: "DeviceId");

        migrationBuilder.CreateIndex(
            name: "IX_FermentationProfile_RecipeVersionId",
            table: "FermentationProfile",
            column: "RecipeVersionId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FermentationStep_ProfileId_Order",
            table: "FermentationStep",
            columns: new[] { "ProfileId", "Order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FermentationStep_RecipeVersionId_ProfileId",
            table: "FermentationStep",
            columns: new[] { "RecipeVersionId", "ProfileId" });

        migrationBuilder.CreateIndex(
            name: "IX_Jobs_DeviceId",
            table: "Jobs",
            column: "DeviceId");

        migrationBuilder.CreateIndex(
            name: "IX_Jobs_RecipeId",
            table: "Jobs",
            column: "RecipeId");

        migrationBuilder.CreateIndex(
            name: "IX_JobStages_JobId",
            table: "JobStages",
            column: "JobId");

        migrationBuilder.CreateIndex(
            name: "IX_JobStages_RecipeStepId",
            table: "JobStages",
            column: "RecipeStepId");

        migrationBuilder.CreateIndex(
            name: "IX_PackagingPlan_RecipeVersionId_PrimingIngredientId",
            table: "PackagingPlan",
            columns: new[] { "RecipeVersionId", "PrimingIngredientId" });

        migrationBuilder.CreateIndex(
            name: "IX_RecipeIngredient_RecipeVersionId_FermentationStepId",
            table: "RecipeIngredient",
            columns: new[] { "RecipeVersionId", "FermentationStepId" });

        migrationBuilder.CreateIndex(
            name: "IX_RecipeIngredient_RecipeVersionId_Order",
            table: "RecipeIngredient",
            columns: new[] { "RecipeVersionId", "Order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecipeIngredient_RecipeVersionId_ProcessStepId",
            table: "RecipeIngredient",
            columns: new[] { "RecipeVersionId", "ProcessStepId" });

        migrationBuilder.CreateIndex(
            name: "IX_RecipeProcessStep_RecipeVersionId_Order",
            table: "RecipeProcessStep",
            columns: new[] { "RecipeVersionId", "Order" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RecipeSteps_RecipeId",
            table: "RecipeSteps",
            column: "RecipeId");

        migrationBuilder.CreateIndex(
            name: "IX_RecipeVersions_RecipeId_RevisionNumber",
            table: "RecipeVersions",
            columns: new[] { "RecipeId", "RevisionNumber" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DeviceReadings");

        migrationBuilder.DropTable(
            name: "FermentableDetail");

        migrationBuilder.DropTable(
            name: "HopDetail");

        migrationBuilder.DropTable(
            name: "JobStages");

        migrationBuilder.DropTable(
            name: "OtherIngredientDetail");

        migrationBuilder.DropTable(
            name: "PackagingPlan");

        migrationBuilder.DropTable(
            name: "TargetWaterProfile");

        migrationBuilder.DropTable(
            name: "WaterDetail");

        migrationBuilder.DropTable(
            name: "YeastDetail");

        migrationBuilder.DropTable(
            name: "Jobs");

        migrationBuilder.DropTable(
            name: "RecipeSteps");

        migrationBuilder.DropTable(
            name: "RecipeIngredient");

        migrationBuilder.DropTable(
            name: "Devices");

        migrationBuilder.DropTable(
            name: "Recipes");

        migrationBuilder.DropTable(
            name: "FermentationStep");

        migrationBuilder.DropTable(
            name: "RecipeProcessStep");

        migrationBuilder.DropTable(
            name: "FermentationProfile");

        migrationBuilder.DropTable(
            name: "RecipeVersions");

        migrationBuilder.DropTable(
            name: "BeerRecipes");
    }
}
