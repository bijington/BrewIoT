using System.Text.Json;
using BrewIoT.Server.Recipes;
using Api = BrewIoT.Shared.Models.V1;

namespace BrewIoT.Server.ApiService.V1;

internal static class RecipeMapper
{
    internal static string Code<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    internal static T Parse<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var item) && Enum.IsDefined(item) && Code(item) == value
            ? item : throw new ArgumentException($"Invalid {typeof(T).Name}.");

    internal static Api.VersionDto ToDto(RecipeVersion version) =>
        new(version.Id, version.RecipeId, version.RevisionNumber, Code(version.Status), version.CreatedUtc,
            version.PublishedUtc, version.ConcurrencyToken, Content(version));

    internal static RecipeVersion ToDomain(Api.RecipeContent source, Guid recipeId, DateTimeOffset now) => new()
    {
        RecipeId = recipeId,
        RevisionNumber = 1,
        CreatedUtc = now,
        Name = source.Name,
        Description = source.Description,
        RecipeType = source.RecipeType is { } fieldRecipeType ? Parse<RecipeType>(fieldRecipeType) : null,
        StyleName = source.StyleName,
        StyleGuide = source.StyleGuide,
        StyleCode = source.StyleCode,
        Author = source.Author,
        Notes = source.Notes,
        BatchVolumeMl = source.BatchVolumeMl,
        BoilVolumeMl = source.BoilVolumeMl,
        BoilDurationSeconds = source.BoilDurationSeconds,
        MashEfficiencyPercent = source.MashEfficiencyPercent,
        BrewhouseEfficiencyPercent = source.BrewhouseEfficiencyPercent,
        TargetOriginalGravity = source.TargetOriginalGravity,
        TargetFinalGravity = source.TargetFinalGravity,
        TargetAbvPercent = source.TargetAbvPercent,
        TargetIbu = source.TargetIbu,
        TargetColourEbc = source.TargetColourEbc,
        CarbonationVolumesCo2 = source.CarbonationVolumesCo2,
        TargetMashPh = source.TargetMashPh,
        Ingredients = source.Ingredients.Select(item => ToDomain(item ?? throw new ArgumentException("Null Ingredients item."))).ToList(),
        ProcessSteps = source.ProcessSteps.Select(item => ToDomain(item ?? throw new ArgumentException("Null ProcessSteps item."))).ToList(),
        Packaging = source.Packaging is { } fieldPackaging ? ToDomain(fieldPackaging) : null,
        TargetWater = source.TargetWater is { } fieldTargetWater ? ToDomain(fieldTargetWater) : null,
        Profile = source.Profile is { } fieldProfile ? ToDomain(fieldProfile) : null,
    };

    internal static Api.RecipeContent Content(RecipeVersion source) => new()
    {
        Name = source.Name,
        Description = source.Description,
        RecipeType = source.RecipeType is { } fieldRecipeType ? Code(fieldRecipeType) : null,
        StyleName = source.StyleName,
        StyleGuide = source.StyleGuide,
        StyleCode = source.StyleCode,
        Author = source.Author,
        Notes = source.Notes,
        BatchVolumeMl = source.BatchVolumeMl,
        BoilVolumeMl = source.BoilVolumeMl,
        BoilDurationSeconds = source.BoilDurationSeconds,
        MashEfficiencyPercent = source.MashEfficiencyPercent,
        BrewhouseEfficiencyPercent = source.BrewhouseEfficiencyPercent,
        TargetOriginalGravity = source.TargetOriginalGravity,
        TargetFinalGravity = source.TargetFinalGravity,
        TargetAbvPercent = source.TargetAbvPercent,
        TargetIbu = source.TargetIbu,
        TargetColourEbc = source.TargetColourEbc,
        CarbonationVolumesCo2 = source.CarbonationVolumesCo2,
        TargetMashPh = source.TargetMashPh,
        Ingredients = source.Ingredients.Select(item => ToDto(item)).ToList(),
        ProcessSteps = source.ProcessSteps.Select(item => ToDto(item)).ToList(),
        Packaging = source.Packaging is { } fieldPackaging ? ToDto(fieldPackaging) : null,
        TargetWater = source.TargetWater is { } fieldTargetWater ? ToDto(fieldTargetWater) : null,
        Profile = source.Profile is { } fieldProfile ? ToDto(fieldProfile) : null,
    };

    internal static RecipeIngredient ToDomain(Api.RecipeIngredientDto source) => new()
    {
        Id = source.Id,
        Order = source.Order,
        Category = Parse<IngredientCategory>(source.Category),
        Name = source.Name,
        Supplier = source.Supplier,
        ProductCode = source.ProductCode,
        AdditionStage = Parse<AdditionStage>(source.AdditionStage),
        AdditionTimingSeconds = source.AdditionTimingSeconds,
        TimingReference = source.TimingReference is { } fieldTimingReference ? Parse<TimingReference>(fieldTimingReference) : null,
        ProcessStepId = source.ProcessStepId,
        FermentationStepId = source.FermentationStepId,
        Notes = source.Notes,
        Fermentable = source.Fermentable is { } fieldFermentable ? ToDomain(fieldFermentable) : null,
        Hop = source.Hop is { } fieldHop ? ToDomain(fieldHop) : null,
        Yeast = source.Yeast is { } fieldYeast ? ToDomain(fieldYeast) : null,
        Water = source.Water is { } fieldWater ? ToDomain(fieldWater) : null,
        Other = source.Other is { } fieldOther ? ToDomain(fieldOther) : null,
    };

    internal static Api.RecipeIngredientDto ToDto(RecipeIngredient source) => new()
    {
        Id = source.Id,
        Order = source.Order,
        Category = Code(source.Category),
        Name = source.Name,
        Supplier = source.Supplier,
        ProductCode = source.ProductCode,
        AdditionStage = Code(source.AdditionStage),
        AdditionTimingSeconds = source.AdditionTimingSeconds,
        TimingReference = source.TimingReference is { } fieldTimingReference ? Code(fieldTimingReference) : null,
        ProcessStepId = source.ProcessStepId,
        FermentationStepId = source.FermentationStepId,
        Notes = source.Notes,
        Fermentable = source.Fermentable is { } fieldFermentable ? ToDto(fieldFermentable) : null,
        Hop = source.Hop is { } fieldHop ? ToDto(fieldHop) : null,
        Yeast = source.Yeast is { } fieldYeast ? ToDto(fieldYeast) : null,
        Water = source.Water is { } fieldWater ? ToDto(fieldWater) : null,
        Other = source.Other is { } fieldOther ? ToDto(fieldOther) : null,
    };

    internal static FermentableDetail ToDomain(Api.FermentableDetailDto source) => new()
    {
        MassGrams = source.MassGrams,
        Type = Parse<FermentableType>(source.Type),
        ColourEbc = source.ColourEbc,
        ExtractPotentialPercent = source.ExtractPotentialPercent,
    };

    internal static Api.FermentableDetailDto ToDto(FermentableDetail source) => new()
    {
        MassGrams = source.MassGrams,
        Type = Code(source.Type),
        ColourEbc = source.ColourEbc,
        ExtractPotentialPercent = source.ExtractPotentialPercent,
    };

    internal static HopDetail ToDomain(Api.HopDetailDto source) => new()
    {
        MassGrams = source.MassGrams,
        Form = source.Form is { } fieldForm ? Parse<HopForm>(fieldForm) : null,
        AlphaAcidPercent = source.AlphaAcidPercent,
        DryHopContactSeconds = source.DryHopContactSeconds,
    };

    internal static Api.HopDetailDto ToDto(HopDetail source) => new()
    {
        MassGrams = source.MassGrams,
        Form = source.Form is { } fieldForm ? Code(fieldForm) : null,
        AlphaAcidPercent = source.AlphaAcidPercent,
        DryHopContactSeconds = source.DryHopContactSeconds,
    };

    internal static YeastDetail ToDomain(Api.YeastDetailDto source) => new()
    {
        Strain = source.Strain,
        Manufacturer = source.Manufacturer,
        Form = source.Form is { } fieldForm ? Parse<YeastForm>(fieldForm) : null,
        Quantity = source.Quantity,
        QuantityUnit = Parse<YeastUnit>(source.QuantityUnit),
        AttenuationPercent = source.AttenuationPercent,
        RecommendedMinC = source.RecommendedMinC,
        RecommendedMaxC = source.RecommendedMaxC,
        PitchTemperatureC = source.PitchTemperatureC,
    };

    internal static Api.YeastDetailDto ToDto(YeastDetail source) => new()
    {
        Strain = source.Strain,
        Manufacturer = source.Manufacturer,
        Form = source.Form is { } fieldForm ? Code(fieldForm) : null,
        Quantity = source.Quantity,
        QuantityUnit = Code(source.QuantityUnit),
        AttenuationPercent = source.AttenuationPercent,
        RecommendedMinC = source.RecommendedMinC,
        RecommendedMaxC = source.RecommendedMaxC,
        PitchTemperatureC = source.PitchTemperatureC,
    };

    internal static WaterDetail ToDomain(Api.WaterDetailDto source) => new()
    {
        VolumeMl = source.VolumeMl,
        SourceName = source.SourceName,
        CalciumMgPerL = source.CalciumMgPerL,
        MagnesiumMgPerL = source.MagnesiumMgPerL,
        SodiumMgPerL = source.SodiumMgPerL,
        ChlorideMgPerL = source.ChlorideMgPerL,
        SulfateMgPerL = source.SulfateMgPerL,
        BicarbonateMgPerL = source.BicarbonateMgPerL,
        Ph = source.Ph,
    };

    internal static Api.WaterDetailDto ToDto(WaterDetail source) => new()
    {
        VolumeMl = source.VolumeMl,
        SourceName = source.SourceName,
        CalciumMgPerL = source.CalciumMgPerL,
        MagnesiumMgPerL = source.MagnesiumMgPerL,
        SodiumMgPerL = source.SodiumMgPerL,
        ChlorideMgPerL = source.ChlorideMgPerL,
        SulfateMgPerL = source.SulfateMgPerL,
        BicarbonateMgPerL = source.BicarbonateMgPerL,
        Ph = source.Ph,
    };

    internal static OtherIngredientDetail ToDomain(Api.OtherIngredientDetailDto source) => new()
    {
        Quantity = source.Quantity,
        Unit = Parse<OtherUnit>(source.Unit),
        Purpose = source.Purpose,
    };

    internal static Api.OtherIngredientDetailDto ToDto(OtherIngredientDetail source) => new()
    {
        Quantity = source.Quantity,
        Unit = Code(source.Unit),
        Purpose = source.Purpose,
    };

    internal static RecipeProcessStep ToDomain(Api.RecipeProcessStepDto source) => new()
    {
        Id = source.Id,
        Order = source.Order,
        Phase = Parse<ProcessPhase>(source.Phase),
        Name = source.Name,
        Instructions = source.Instructions,
        TargetC = source.TargetC,
        DurationSeconds = source.DurationSeconds,
        VolumeMl = source.VolumeMl,
    };

    internal static Api.RecipeProcessStepDto ToDto(RecipeProcessStep source) => new()
    {
        Id = source.Id,
        Order = source.Order,
        Phase = Code(source.Phase),
        Name = source.Name,
        Instructions = source.Instructions,
        TargetC = source.TargetC,
        DurationSeconds = source.DurationSeconds,
        VolumeMl = source.VolumeMl,
    };

    internal static PackagingPlan ToDomain(Api.PackagingPlanDto source) => new()
    {
        Method = Parse<PackagingMethod>(source.Method),
        PackagedVolumeMl = source.PackagedVolumeMl,
        TargetCarbonationVolumesCo2 = source.TargetCarbonationVolumesCo2,
        PrimingIngredientId = source.PrimingIngredientId,
        ConditioningTemperatureC = source.ConditioningTemperatureC,
        ConditioningDurationSeconds = source.ConditioningDurationSeconds,
        Notes = source.Notes,
    };

    internal static Api.PackagingPlanDto ToDto(PackagingPlan source) => new()
    {
        Method = Code(source.Method),
        PackagedVolumeMl = source.PackagedVolumeMl,
        TargetCarbonationVolumesCo2 = source.TargetCarbonationVolumesCo2,
        PrimingIngredientId = source.PrimingIngredientId,
        ConditioningTemperatureC = source.ConditioningTemperatureC,
        ConditioningDurationSeconds = source.ConditioningDurationSeconds,
        Notes = source.Notes,
    };

    internal static TargetWaterProfile ToDomain(Api.TargetWaterProfileDto source) => new()
    {
        CalciumMgPerL = source.CalciumMgPerL,
        MagnesiumMgPerL = source.MagnesiumMgPerL,
        SodiumMgPerL = source.SodiumMgPerL,
        ChlorideMgPerL = source.ChlorideMgPerL,
        SulfateMgPerL = source.SulfateMgPerL,
        BicarbonateMgPerL = source.BicarbonateMgPerL,
        Notes = source.Notes,
    };

    internal static Api.TargetWaterProfileDto ToDto(TargetWaterProfile source) => new()
    {
        CalciumMgPerL = source.CalciumMgPerL,
        MagnesiumMgPerL = source.MagnesiumMgPerL,
        SodiumMgPerL = source.SodiumMgPerL,
        ChlorideMgPerL = source.ChlorideMgPerL,
        SulfateMgPerL = source.SulfateMgPerL,
        BicarbonateMgPerL = source.BicarbonateMgPerL,
        Notes = source.Notes,
    };

    internal static FermentationProfile ToDomain(Api.FermentationProfileDto source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Notes = source.Notes,
        Steps = source.Steps.Select(item => ToDomain(item ?? throw new ArgumentException("Null Steps item."))).ToList(),
    };

    internal static Api.FermentationProfileDto ToDto(FermentationProfile source) => new()
    {
        Id = source.Id,
        Name = source.Name,
        Notes = source.Notes,
        Steps = source.Steps.Select(item => ToDto(item)).ToList(),
    };

    internal static FermentationStep ToDomain(Api.FermentationStepDto source) => new()
    {
        Id = source.Id,
        Order = source.Order,
        Name = source.Name,
        Phase = Parse<FermentationPhase>(source.Phase),
        TargetC = source.TargetC,
        DurationSeconds = source.DurationSeconds,
        ToleranceC = source.ToleranceC,
        ControlMode = Parse<ControlMode>(source.ControlMode),
        TimingMode = Parse<TimingMode>(source.TimingMode),
        StabilisationSeconds = source.StabilisationSeconds,
        ReachTimeoutSeconds = source.ReachTimeoutSeconds,
    };

    internal static Api.FermentationStepDto ToDto(FermentationStep source) => new()
    {
        Id = source.Id,
        Order = source.Order,
        Name = source.Name,
        Phase = Code(source.Phase),
        TargetC = source.TargetC,
        DurationSeconds = source.DurationSeconds,
        ToleranceC = source.ToleranceC,
        ControlMode = Code(source.ControlMode),
        TimingMode = Code(source.TimingMode),
        StabilisationSeconds = source.StabilisationSeconds,
        ReachTimeoutSeconds = source.ReachTimeoutSeconds,
    };
}
