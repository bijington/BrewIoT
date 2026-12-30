namespace BrewIoT.Server.Recipes;

public enum RevisionStatus { Draft, Published }
public enum RecipeType { AllGrain, Extract, PartialMash }
public enum IngredientCategory { Fermentable, Hop, Yeast, Water, Salt, Other }
public enum AdditionStage { Mash, Sparge, Boil, Whirlpool, Fermentation, Conditioning, Packaging, Other }
public enum TimingReference { BeforeEnd, AfterStart, ContactDuration }
public enum FermentableType { Grain, Extract, Sugar, Adjunct, Other }
public enum HopForm { Pellet, Whole, Extract }
public enum YeastForm { Dry, Liquid, Slurry, Other }
public enum YeastUnit { Gram, Millilitre, Package, CellCount }
public enum OtherUnit { Gram, Millilitre, Item }
public enum ProcessPhase { Mash, Sparge, Boil, Whirlpool, Chill, Packaging, Other }
public enum PackagingMethod { Bottle, Keg, Other }
public enum FermentationPhase { Fermentation, Conditioning, ColdCrash }
public enum ControlMode { Heat, Cool, Auto }
public enum TimingMode { FromTarget, FromStageStart }

public sealed record BeerRecipe
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }
    public string? Description { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public required DateTimeOffset UpdatedUtc { get; init; }
    public DateTimeOffset? ArchivedUtc { get; init; }
}

public sealed record RecipeVersion
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid RecipeId { get; init; }
    public required int RevisionNumber { get; init; }
    public RevisionStatus Status { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public RecipeType? RecipeType { get; init; }
    public string? StyleName { get; init; }
    public string? StyleGuide { get; init; }
    public string? StyleCode { get; init; }
    public string? Author { get; init; }
    public string? Notes { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset? PublishedUtc { get; init; }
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
    public Guid ConcurrencyToken { get; init; } = Guid.NewGuid();
    public List<RecipeIngredient> Ingredients { get; init; } = [];
    public List<RecipeProcessStep> ProcessSteps { get; init; } = [];
    public PackagingPlan? Packaging { get; init; }
    public TargetWaterProfile? TargetWater { get; init; }
    public FermentationProfile? Profile { get; init; }
}

public sealed record RecipeIngredient
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int Order { get; init; }
    public required IngredientCategory Category { get; init; }
    public required string Name { get; init; }
    public string? Supplier { get; init; }
    public string? ProductCode { get; init; }
    public required AdditionStage AdditionStage { get; init; }
    public long? AdditionTimingSeconds { get; init; }
    public TimingReference? TimingReference { get; init; }
    public Guid? ProcessStepId { get; init; }
    public Guid? FermentationStepId { get; init; }
    public string? Notes { get; init; }
    public FermentableDetail? Fermentable { get; init; }
    public HopDetail? Hop { get; init; }
    public YeastDetail? Yeast { get; init; }
    public WaterDetail? Water { get; init; }
    public OtherIngredientDetail? Other { get; init; }
}

public sealed record FermentableDetail
{
    public required decimal MassGrams { get; init; }
    public required FermentableType Type { get; init; }
    public decimal? ColourEbc { get; init; }
    public decimal? ExtractPotentialPercent { get; init; }
}

public sealed record HopDetail
{
    public required decimal MassGrams { get; init; }
    public HopForm? Form { get; init; }
    public decimal? AlphaAcidPercent { get; init; }
    public long? DryHopContactSeconds { get; init; }
}

public sealed record YeastDetail
{
    public string? Strain { get; init; }
    public string? Manufacturer { get; init; }
    public YeastForm? Form { get; init; }
    public required decimal Quantity { get; init; }
    public required YeastUnit QuantityUnit { get; init; }
    public decimal? AttenuationPercent { get; init; }
    public decimal? RecommendedMinC { get; init; }
    public decimal? RecommendedMaxC { get; init; }
    public decimal? PitchTemperatureC { get; init; }
}

public sealed record WaterDetail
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

public sealed record OtherIngredientDetail
{
    public required decimal Quantity { get; init; }
    public required OtherUnit Unit { get; init; }
    public string? Purpose { get; init; }
}

public sealed record RecipeProcessStep
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int Order { get; init; }
    public required ProcessPhase Phase { get; init; }
    public required string Name { get; init; }
    public string? Instructions { get; init; }
    public decimal? TargetC { get; init; }
    public long? DurationSeconds { get; init; }
    public long? VolumeMl { get; init; }
}

public sealed record PackagingPlan
{
    public required PackagingMethod Method { get; init; }
    public long? PackagedVolumeMl { get; init; }
    public decimal? TargetCarbonationVolumesCo2 { get; init; }
    public Guid? PrimingIngredientId { get; init; }
    public decimal? ConditioningTemperatureC { get; init; }
    public long? ConditioningDurationSeconds { get; init; }
    public string? Notes { get; init; }
}

public sealed record TargetWaterProfile
{
    public decimal? CalciumMgPerL { get; init; }
    public decimal? MagnesiumMgPerL { get; init; }
    public decimal? SodiumMgPerL { get; init; }
    public decimal? ChlorideMgPerL { get; init; }
    public decimal? SulfateMgPerL { get; init; }
    public decimal? BicarbonateMgPerL { get; init; }
    public string? Notes { get; init; }
}

public sealed record FermentationProfile
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; init; }
    public string? Notes { get; init; }
    public List<FermentationStep> Steps { get; init; } = [];
}

public sealed record FermentationStep
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required int Order { get; init; }
    public required string Name { get; init; }
    public required FermentationPhase Phase { get; init; }
    public required decimal TargetC { get; init; }
    public required long DurationSeconds { get; init; }
    public required decimal ToleranceC { get; init; }
    public required ControlMode ControlMode { get; init; }
    public required TimingMode TimingMode { get; init; }
    public required long StabilisationSeconds { get; init; }
    public long? ReachTimeoutSeconds { get; init; }
}
