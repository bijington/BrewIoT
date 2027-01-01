using System;
using System.Collections.Generic;

namespace BrewIoT.Shared.Models.V1;

public sealed record RecipeContent
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? RecipeType { get; init; }
    public string? StyleName { get; init; }
    public string? StyleGuide { get; init; }
    public string? StyleCode { get; init; }
    public string? Author { get; init; }
    public string? Notes { get; init; }
    public long? BatchVolumeMl { get; init; }
    public long? BoilVolumeMl { get; init; }
    public long? BoilDurationSeconds { get; init; }
    public decimal? MashEfficiencyPercent { get; init; }
    public decimal? BrewhouseEfficiencyPercent { get; init; }
    public decimal? TargetOriginalGravity { get; init; }
    public decimal? TargetFinalGravity { get; init; }
    public decimal? TargetAbvPercent { get; init; }
    public decimal? TargetIbu { get; init; }
    public decimal? TargetColourEbc { get; init; }
    public decimal? CarbonationVolumesCo2 { get; init; }
    public decimal? TargetMashPh { get; init; }
    public List<RecipeIngredientDto> Ingredients { get; init; } = [];
    public List<RecipeProcessStepDto> ProcessSteps { get; init; } = [];
    public PackagingPlanDto? Packaging { get; init; }
    public TargetWaterProfileDto? TargetWater { get; init; }
    public FermentationProfileDto? Profile { get; init; }
}

public sealed record RecipeIngredientDto
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int Order { get; init; }
    public required string Category { get; init; }
    public required string Name { get; init; }
    public string? Supplier { get; init; }
    public string? ProductCode { get; init; }
    public required string AdditionStage { get; init; }
    public long? AdditionTimingSeconds { get; init; }
    public string? TimingReference { get; init; }
    public Guid? ProcessStepId { get; init; }
    public Guid? FermentationStepId { get; init; }
    public string? Notes { get; init; }
    public FermentableDetailDto? Fermentable { get; init; }
    public HopDetailDto? Hop { get; init; }
    public YeastDetailDto? Yeast { get; init; }
    public WaterDetailDto? Water { get; init; }
    public OtherIngredientDetailDto? Other { get; init; }
}

public sealed record FermentableDetailDto
{
    public required decimal MassGrams { get; init; }
    public required string Type { get; init; }
    public decimal? ColourEbc { get; init; }
    public decimal? ExtractPotentialPercent { get; init; }
}

public sealed record HopDetailDto
{
    public required decimal MassGrams { get; init; }
    public string? Form { get; init; }
    public decimal? AlphaAcidPercent { get; init; }
    public long? DryHopContactSeconds { get; init; }
}

public sealed record YeastDetailDto
{
    public string? Strain { get; init; }
    public string? Manufacturer { get; init; }
    public string? Form { get; init; }
    public required decimal Quantity { get; init; }
    public required string QuantityUnit { get; init; }
    public decimal? AttenuationPercent { get; init; }
    public decimal? RecommendedMinC { get; init; }
    public decimal? RecommendedMaxC { get; init; }
    public decimal? PitchTemperatureC { get; init; }
}

public sealed record WaterDetailDto
{
    public required long VolumeMl { get; init; }
    public string? SourceName { get; init; }
    public decimal? CalciumMgPerL { get; init; }
    public decimal? MagnesiumMgPerL { get; init; }
    public decimal? SodiumMgPerL { get; init; }
    public decimal? ChlorideMgPerL { get; init; }
    public decimal? SulfateMgPerL { get; init; }
    public decimal? BicarbonateMgPerL { get; init; }
    public decimal? Ph { get; init; }
}

public sealed record OtherIngredientDetailDto
{
    public required decimal Quantity { get; init; }
    public required string Unit { get; init; }
    public string? Purpose { get; init; }
}

public sealed record RecipeProcessStepDto
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int Order { get; init; }
    public required string Phase { get; init; }
    public required string Name { get; init; }
    public string? Instructions { get; init; }
    public decimal? TargetC { get; init; }
    public long? DurationSeconds { get; init; }
    public long? VolumeMl { get; init; }
}

public sealed record PackagingPlanDto
{
    public required string Method { get; init; }
    public long? PackagedVolumeMl { get; init; }
    public decimal? TargetCarbonationVolumesCo2 { get; init; }
    public Guid? PrimingIngredientId { get; init; }
    public decimal? ConditioningTemperatureC { get; init; }
    public long? ConditioningDurationSeconds { get; init; }
    public string? Notes { get; init; }
}

public sealed record TargetWaterProfileDto
{
    public decimal? CalciumMgPerL { get; init; }
    public decimal? MagnesiumMgPerL { get; init; }
    public decimal? SodiumMgPerL { get; init; }
    public decimal? ChlorideMgPerL { get; init; }
    public decimal? SulfateMgPerL { get; init; }
    public decimal? BicarbonateMgPerL { get; init; }
    public string? Notes { get; init; }
}

public sealed record FermentationProfileDto
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }
    public string? Notes { get; init; }
    public List<FermentationStepDto> Steps { get; init; } = [];
}

public sealed record FermentationStepDto
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int Order { get; init; }
    public required string Name { get; init; }
    public required string Phase { get; init; }
    public required decimal TargetC { get; init; }
    public required long DurationSeconds { get; init; }
    public required decimal ToleranceC { get; init; }
    public required string ControlMode { get; init; }
    public required string TimingMode { get; init; }
    public required long StabilisationSeconds { get; init; }
    public long? ReachTimeoutSeconds { get; init; }
}
