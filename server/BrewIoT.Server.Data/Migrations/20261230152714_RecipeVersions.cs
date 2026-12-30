using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewIoT.Server.Data.Migrations;

/// <inheritdoc />
public partial class _20261230152714_RecipeVersions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "BeerRecipes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                ArchivedUtc = table.Column<long>(type: "INTEGER", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BeerRecipes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RecipeVersions",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                RecipeId = table.Column<Guid>(type: "TEXT", nullable: false),
                RevisionNumber = table.Column<int>(type: "INTEGER", nullable: false),
                Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Description = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true),
                RecipeType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                StyleName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                StyleGuide = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                StyleCode = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                Author = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true),
                CreatedUtc = table.Column<long>(type: "INTEGER", nullable: false),
                PublishedUtc = table.Column<long>(type: "INTEGER", nullable: true),
                BatchVolumeMl = table.Column<long>(type: "INTEGER", nullable: true),
                BoilVolumeMl = table.Column<long>(type: "INTEGER", nullable: true),
                BoilDurationSeconds = table.Column<long>(type: "INTEGER", nullable: true),
                MashEfficiencyPercent = table.Column<long>(type: "INTEGER", nullable: true),
                BrewhouseEfficiencyPercent = table.Column<long>(type: "INTEGER", nullable: true),
                TargetOriginalGravity = table.Column<int>(type: "INTEGER", nullable: true),
                TargetFinalGravity = table.Column<int>(type: "INTEGER", nullable: true),
                TargetAbvPercent = table.Column<long>(type: "INTEGER", nullable: true),
                TargetIbu = table.Column<long>(type: "INTEGER", nullable: true),
                TargetColourEbc = table.Column<long>(type: "INTEGER", nullable: true),
                CarbonationVolumesCo2 = table.Column<long>(type: "INTEGER", nullable: true),
                TargetMashPh = table.Column<long>(type: "INTEGER", nullable: true),
                ConcurrencyToken = table.Column<Guid>(type: "TEXT", nullable: false)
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
            name: "FermentationProfile",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Notes = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "TEXT", nullable: false)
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
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Order = table.Column<int>(type: "INTEGER", nullable: false),
                Phase = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Instructions = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true),
                TargetC = table.Column<int>(type: "INTEGER", nullable: true),
                DurationSeconds = table.Column<long>(type: "INTEGER", nullable: true),
                VolumeMl = table.Column<long>(type: "INTEGER", nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "TEXT", nullable: false)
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
                RecipeVersionId = table.Column<Guid>(type: "TEXT", nullable: false),
                CalciumMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                MagnesiumMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                SodiumMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                ChlorideMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                SulfateMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                BicarbonateMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true)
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
            name: "FermentationStep",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Order = table.Column<int>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Phase = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                TargetC = table.Column<int>(type: "INTEGER", nullable: false),
                DurationSeconds = table.Column<long>(type: "INTEGER", nullable: false),
                ToleranceC = table.Column<int>(type: "INTEGER", nullable: false),
                ControlMode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                TimingMode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                StabilisationSeconds = table.Column<long>(type: "INTEGER", nullable: false),
                ReachTimeoutSeconds = table.Column<long>(type: "INTEGER", nullable: true),
                ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                RecipeVersionId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FermentationStep", x => x.Id);
                table.UniqueConstraint("AK_FermentationStep_RecipeVersionId_Id", x => new { x.RecipeVersionId, x.Id });
                table.CheckConstraint("CK_Step", "\"Order\" > 0 AND \"DurationSeconds\" > 0 AND \"ToleranceC\" > 0");
                table.ForeignKey(
                    name: "FK_FermentationStep_FermentationProfile_RecipeVersionId_ProfileId",
                    columns: x => new { x.RecipeVersionId, x.ProfileId },
                    principalTable: "FermentationProfile",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "RecipeIngredient",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Order = table.Column<int>(type: "INTEGER", nullable: false),
                Category = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Supplier = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                ProductCode = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                AdditionStage = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                AdditionTimingSeconds = table.Column<long>(type: "INTEGER", nullable: true),
                TimingReference = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                ProcessStepId = table.Column<Guid>(type: "TEXT", nullable: true),
                FermentationStepId = table.Column<Guid>(type: "TEXT", nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true),
                RecipeVersionId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RecipeIngredient", x => x.Id);
                table.UniqueConstraint("AK_RecipeIngredient_RecipeVersionId_Id", x => new { x.RecipeVersionId, x.Id });
                table.CheckConstraint("CK_IngredientLink", "\"ProcessStepId\" IS NULL OR \"FermentationStepId\" IS NULL");
                table.CheckConstraint("CK_IngredientOrder", "\"Order\" > 0");
                table.ForeignKey(
                    name: "FK_RecipeIngredient_FermentationStep_RecipeVersionId_FermentationStepId",
                    columns: x => new { x.RecipeVersionId, x.FermentationStepId },
                    principalTable: "FermentationStep",
                    principalColumns: new[] { "RecipeVersionId", "Id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RecipeIngredient_RecipeProcessStep_RecipeVersionId_ProcessStepId",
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
                IngredientId = table.Column<Guid>(type: "TEXT", nullable: false),
                MassGrams = table.Column<long>(type: "INTEGER", nullable: false),
                Type = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                ColourEbc = table.Column<long>(type: "INTEGER", nullable: true),
                ExtractPotentialPercent = table.Column<long>(type: "INTEGER", nullable: true)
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
                IngredientId = table.Column<Guid>(type: "TEXT", nullable: false),
                MassGrams = table.Column<long>(type: "INTEGER", nullable: false),
                Form = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                AlphaAcidPercent = table.Column<long>(type: "INTEGER", nullable: true),
                DryHopContactSeconds = table.Column<long>(type: "INTEGER", nullable: true)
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
                IngredientId = table.Column<Guid>(type: "TEXT", nullable: false),
                Quantity = table.Column<long>(type: "INTEGER", nullable: false),
                Unit = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Purpose = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true)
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
                RecipeVersionId = table.Column<Guid>(type: "TEXT", nullable: false),
                Method = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                PackagedVolumeMl = table.Column<long>(type: "INTEGER", nullable: true),
                TargetCarbonationVolumesCo2 = table.Column<long>(type: "INTEGER", nullable: true),
                PrimingIngredientId = table.Column<Guid>(type: "TEXT", nullable: true),
                ConditioningTemperatureC = table.Column<int>(type: "INTEGER", nullable: true),
                ConditioningDurationSeconds = table.Column<long>(type: "INTEGER", nullable: true),
                Notes = table.Column<string>(type: "TEXT", maxLength: 8000, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PackagingPlan", x => x.RecipeVersionId);
                table.ForeignKey(
                    name: "FK_PackagingPlan_RecipeIngredient_RecipeVersionId_PrimingIngredientId",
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
                IngredientId = table.Column<Guid>(type: "TEXT", nullable: false),
                VolumeMl = table.Column<long>(type: "INTEGER", nullable: false),
                SourceName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                CalciumMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                MagnesiumMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                SodiumMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                ChlorideMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                SulfateMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                BicarbonateMgPerL = table.Column<long>(type: "INTEGER", nullable: true),
                Ph = table.Column<long>(type: "INTEGER", nullable: true)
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
                IngredientId = table.Column<Guid>(type: "TEXT", nullable: false),
                Strain = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                Manufacturer = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                Form = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                Quantity = table.Column<long>(type: "INTEGER", nullable: false),
                QuantityUnit = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                AttenuationPercent = table.Column<long>(type: "INTEGER", nullable: true),
                RecommendedMinC = table.Column<int>(type: "INTEGER", nullable: true),
                RecommendedMaxC = table.Column<int>(type: "INTEGER", nullable: true),
                PitchTemperatureC = table.Column<int>(type: "INTEGER", nullable: true)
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
            name: "IX_RecipeVersions_RecipeId_RevisionNumber",
            table: "RecipeVersions",
            columns: new[] { "RecipeId", "RevisionNumber" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FermentableDetail");

        migrationBuilder.DropTable(
            name: "HopDetail");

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
            name: "RecipeIngredient");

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
