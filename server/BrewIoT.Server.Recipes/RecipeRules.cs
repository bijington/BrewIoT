namespace BrewIoT.Server.Recipes;

public static class RecipeRules
{
    public static bool UsesInt32(string field) => field.EndsWith("C", StringComparison.Ordinal)
        || field.EndsWith("Gravity", StringComparison.Ordinal);

    public static decimal Scale(string field) => field switch
    {
        "Quantity" => 1_000_000m,
        var name when name.EndsWith("Gravity", StringComparison.Ordinal) => 100_000m,
        _ => 1_000m
    };

    public static long Encode(string field, decimal value)
    {
        var scale = Scale(field);
        var min = UsesInt32(field) ? int.MinValue : long.MinValue;
        var max = UsesInt32(field) ? int.MaxValue : long.MaxValue;
        Require(value >= min / scale && value <= max / scale && decimal.Truncate(value * scale) == value * scale, field);
        return (long)(value * scale);
    }

    static void Require(bool valid, string field)
    {
        if (!valid) throw new ArgumentException($"Invalid recipe field {field}.", field);
    }

    static void Number(decimal? value, string field, decimal minimum = 0, decimal maximum = decimal.MaxValue)
    {
        if (value is not decimal number) return;
        Require(number >= minimum && number <= maximum, field);
        Encode(field, number);
    }

    static void Label(string? value, string field, int length = 200)
    {
        if (value != null)
            Require(value.Length > 0 && value.Length <= length && (length == 8000 || value == value.Trim()), field);
    }

    static void Ordered<T>(List<T> items, Func<T, int> order, Func<T, Guid> id)
    {
        Require(items.Select(order).Order().SequenceEqual(Enumerable.Range(1, items.Count)), "Order");
        Require(items.Select(id).Distinct().Count() == items.Count, "Id");
    }

    public static void Validate(BeerRecipe v)
    {
        Require(v.Id != Guid.Empty, nameof(v.Id));
        Require(v.Name != null, nameof(v.Name));
        Label(v.Name, nameof(v.Name));
        Label(v.Description, nameof(v.Description), 8000);
        Require(v.CreatedUtc.Offset == TimeSpan.Zero, nameof(v.CreatedUtc));
        Require(v.UpdatedUtc.Offset == TimeSpan.Zero, nameof(v.UpdatedUtc));
        Require(v.ArchivedUtc == null || v.ArchivedUtc.Value.Offset == TimeSpan.Zero, nameof(v.ArchivedUtc));
    }

    public static void Validate(RecipeVersion v)
    {
        Require(v.Id != Guid.Empty, nameof(v.Id));
        Require(v.RecipeId != Guid.Empty, nameof(v.RecipeId));
        Require(v.RevisionNumber > 0, nameof(v.RevisionNumber));
        Require(Enum.IsDefined(v.Status), nameof(v.Status));
        Require(v.Name != null, nameof(v.Name));
        Label(v.Name, nameof(v.Name));
        Label(v.Description, nameof(v.Description), 8000);
        Require(v.RecipeType == null || Enum.IsDefined(v.RecipeType.Value), nameof(v.RecipeType));
        Label(v.StyleName, nameof(v.StyleName));
        Label(v.StyleGuide, nameof(v.StyleGuide));
        Label(v.StyleCode, nameof(v.StyleCode));
        Label(v.Author, nameof(v.Author));
        Label(v.Notes, nameof(v.Notes), 8000);
        Require(v.CreatedUtc.Offset == TimeSpan.Zero, nameof(v.CreatedUtc));
        Require(v.PublishedUtc == null || v.PublishedUtc.Value.Offset == TimeSpan.Zero, nameof(v.PublishedUtc));
        Require(v.BatchVolumeMl is > 0 or null, nameof(v.BatchVolumeMl));
        Require(v.BoilVolumeMl is > 0 or null, nameof(v.BoilVolumeMl));
        Require(v.BoilDurationSeconds is >= 0 or null, nameof(v.BoilDurationSeconds));
        Number(v.MashEfficiencyPercent, nameof(v.MashEfficiencyPercent), 0, 100);
        Number(v.BrewhouseEfficiencyPercent, nameof(v.BrewhouseEfficiencyPercent), 0, 100);
        Number(v.TargetOriginalGravity, nameof(v.TargetOriginalGravity), 0.00001m);
        Number(v.TargetFinalGravity, nameof(v.TargetFinalGravity), 0.00001m);
        Number(v.TargetAbvPercent, nameof(v.TargetAbvPercent), 0, 100);
        Number(v.TargetIbu, nameof(v.TargetIbu));
        Number(v.TargetColourEbc, nameof(v.TargetColourEbc));
        Number(v.CarbonationVolumesCo2, nameof(v.CarbonationVolumesCo2));
        Number(v.TargetMashPh, nameof(v.TargetMashPh), 0, 14);
        Require(v.ConcurrencyToken != Guid.Empty, nameof(v.ConcurrencyToken));
        Ordered(v.Ingredients, item => item.Order, item => item.Id);
        foreach (var item in v.Ingredients) Validate(item);
        Ordered(v.ProcessSteps, item => item.Order, item => item.Id);
        foreach (var item in v.ProcessSteps) Validate(item);
        if (v.Packaging is { } packaging) Validate(packaging);
        if (v.TargetWater is { } targetWater) Validate(targetWater);
        if (v.Profile is { } profile) Validate(profile);
        Require((v.Status == RevisionStatus.Published) == v.PublishedUtc.HasValue, nameof(v.Status));
        Require(v.PublishedUtc is null || v.PublishedUtc >= v.CreatedUtc, nameof(v.PublishedUtc));
        foreach (var ingredient in v.Ingredients)
        {
            if (ingredient.ProcessStepId is Guid manual)
                Require(v.ProcessSteps.Any(s => s.Id == manual), nameof(ingredient.ProcessStepId));
            if (ingredient.FermentationStepId is Guid stage)
                Require(v.Profile?.Steps.Any(s => s.Id == stage) == true, nameof(ingredient.FermentationStepId));
        }
        if (v.Packaging?.PrimingIngredientId is Guid priming)
            Require(v.Ingredients.Any(i => i.Id == priming), nameof(PackagingPlan.PrimingIngredientId));
    }

    static void Validate(RecipeIngredient v)
    {
        Require(v.Id != Guid.Empty, nameof(v.Id));
        Require(v.Order > 0, nameof(v.Order));
        Require(Enum.IsDefined(v.Category), nameof(v.Category));
        Require(v.Name != null, nameof(v.Name));
        Label(v.Name, nameof(v.Name));
        Label(v.Supplier, nameof(v.Supplier));
        Label(v.ProductCode, nameof(v.ProductCode));
        Require(Enum.IsDefined(v.AdditionStage), nameof(v.AdditionStage));
        Require(v.AdditionTimingSeconds is >= 0 or null, nameof(v.AdditionTimingSeconds));
        Require(v.TimingReference == null || Enum.IsDefined(v.TimingReference.Value), nameof(v.TimingReference));
        Require(v.ProcessStepId != Guid.Empty, nameof(v.ProcessStepId));
        Require(v.FermentationStepId != Guid.Empty, nameof(v.FermentationStepId));
        Label(v.Notes, nameof(v.Notes), 8000);
        if (v.Fermentable is { } fermentable) Validate(fermentable);
        if (v.Hop is { } hop) Validate(hop);
        if (v.Yeast is { } yeast) Validate(yeast);
        if (v.Water is { } water) Validate(water);
        if (v.Other is { } other) Validate(other);
        Require(v.ProcessStepId is null || v.FermentationStepId is null, nameof(v.ProcessStepId));
        Require(v.AdditionTimingSeconds.HasValue == v.TimingReference.HasValue, nameof(v.TimingReference));
        Require((v.Fermentable != null) == (v.Category == IngredientCategory.Fermentable)
            && (v.Hop != null) == (v.Category == IngredientCategory.Hop)
            && (v.Yeast != null) == (v.Category == IngredientCategory.Yeast)
            && (v.Water != null) == (v.Category == IngredientCategory.Water)
            && (v.Other != null) == (v.Category is IngredientCategory.Salt or IngredientCategory.Other), nameof(v.Category));
    }

    static void Validate(FermentableDetail v)
    {
        Number(v.MassGrams, nameof(v.MassGrams), 0.001m);
        Require(Enum.IsDefined(v.Type), nameof(v.Type));
        Number(v.ColourEbc, nameof(v.ColourEbc));
        Number(v.ExtractPotentialPercent, nameof(v.ExtractPotentialPercent), 0, 100);
    }

    static void Validate(HopDetail v)
    {
        Number(v.MassGrams, nameof(v.MassGrams), 0.001m);
        Require(v.Form == null || Enum.IsDefined(v.Form.Value), nameof(v.Form));
        Number(v.AlphaAcidPercent, nameof(v.AlphaAcidPercent), 0, 100);
        Require(v.DryHopContactSeconds is >= 0 or null, nameof(v.DryHopContactSeconds));
    }

    static void Validate(YeastDetail v)
    {
        Label(v.Strain, nameof(v.Strain));
        Label(v.Manufacturer, nameof(v.Manufacturer));
        Require(v.Form == null || Enum.IsDefined(v.Form.Value), nameof(v.Form));
        Number(v.Quantity, nameof(v.Quantity), 0.000001m);
        Require(Enum.IsDefined(v.QuantityUnit), nameof(v.QuantityUnit));
        Number(v.AttenuationPercent, nameof(v.AttenuationPercent), 0, 100);
        Number(v.RecommendedMinC, nameof(v.RecommendedMinC), -273.15m);
        Number(v.RecommendedMaxC, nameof(v.RecommendedMaxC), -273.15m);
        Number(v.PitchTemperatureC, nameof(v.PitchTemperatureC), -273.15m);
        Require(!(v.RecommendedMinC > v.RecommendedMaxC), nameof(v.RecommendedMinC));
    }

    static void Validate(WaterDetail v)
    {
        Require(v.VolumeMl is > 0, nameof(v.VolumeMl));
        Label(v.SourceName, nameof(v.SourceName));
        Number(v.CalciumMgPerL, nameof(v.CalciumMgPerL));
        Number(v.MagnesiumMgPerL, nameof(v.MagnesiumMgPerL));
        Number(v.SodiumMgPerL, nameof(v.SodiumMgPerL));
        Number(v.ChlorideMgPerL, nameof(v.ChlorideMgPerL));
        Number(v.SulfateMgPerL, nameof(v.SulfateMgPerL));
        Number(v.BicarbonateMgPerL, nameof(v.BicarbonateMgPerL));
        Number(v.Ph, nameof(v.Ph), 0, 14);
    }

    static void Validate(OtherIngredientDetail v)
    {
        Number(v.Quantity, nameof(v.Quantity), 0.000001m);
        Require(Enum.IsDefined(v.Unit), nameof(v.Unit));
        Label(v.Purpose, nameof(v.Purpose));
    }

    static void Validate(RecipeProcessStep v)
    {
        Require(v.Id != Guid.Empty, nameof(v.Id));
        Require(v.Order > 0, nameof(v.Order));
        Require(Enum.IsDefined(v.Phase), nameof(v.Phase));
        Require(v.Name != null, nameof(v.Name));
        Label(v.Name, nameof(v.Name));
        Label(v.Instructions, nameof(v.Instructions), 8000);
        Number(v.TargetC, nameof(v.TargetC), -273.15m);
        Require(v.DurationSeconds is >= 0 or null, nameof(v.DurationSeconds));
        Require(v.VolumeMl is > 0 or null, nameof(v.VolumeMl));
    }

    static void Validate(PackagingPlan v)
    {
        Require(Enum.IsDefined(v.Method), nameof(v.Method));
        Require(v.PackagedVolumeMl is > 0 or null, nameof(v.PackagedVolumeMl));
        Number(v.TargetCarbonationVolumesCo2, nameof(v.TargetCarbonationVolumesCo2));
        Require(v.PrimingIngredientId != Guid.Empty, nameof(v.PrimingIngredientId));
        Number(v.ConditioningTemperatureC, nameof(v.ConditioningTemperatureC), -273.15m);
        Require(v.ConditioningDurationSeconds is >= 0 or null, nameof(v.ConditioningDurationSeconds));
        Label(v.Notes, nameof(v.Notes), 8000);
    }

    static void Validate(TargetWaterProfile v)
    {
        Number(v.CalciumMgPerL, nameof(v.CalciumMgPerL));
        Number(v.MagnesiumMgPerL, nameof(v.MagnesiumMgPerL));
        Number(v.SodiumMgPerL, nameof(v.SodiumMgPerL));
        Number(v.ChlorideMgPerL, nameof(v.ChlorideMgPerL));
        Number(v.SulfateMgPerL, nameof(v.SulfateMgPerL));
        Number(v.BicarbonateMgPerL, nameof(v.BicarbonateMgPerL));
        Label(v.Notes, nameof(v.Notes), 8000);
    }

    public static void Validate(FermentationProfile v)
    {
        Require(v.Id != Guid.Empty, nameof(v.Id));
        Require(v.Name != null, nameof(v.Name));
        Label(v.Name, nameof(v.Name));
        Label(v.Notes, nameof(v.Notes), 8000);
        Require(v.Steps.Count <= 32, nameof(v.Steps));
        Ordered(v.Steps, item => item.Order, item => item.Id);
        foreach (var item in v.Steps) Validate(item);
    }

    static void Validate(FermentationStep v)
    {
        Require(v.Id != Guid.Empty, nameof(v.Id));
        Require(v.Order > 0, nameof(v.Order));
        Require(v.Name != null, nameof(v.Name));
        Label(v.Name, nameof(v.Name));
        Require(Enum.IsDefined(v.Phase), nameof(v.Phase));
        Number(v.TargetC, nameof(v.TargetC), -273.15m);
        Require(v.DurationSeconds is > 0, nameof(v.DurationSeconds));
        Number(v.ToleranceC, nameof(v.ToleranceC), 0.001m);
        Require(Enum.IsDefined(v.ControlMode), nameof(v.ControlMode));
        Require(Enum.IsDefined(v.TimingMode), nameof(v.TimingMode));
        Require(v.StabilisationSeconds is >= 0, nameof(v.StabilisationSeconds));
        const long max = long.MaxValue / TimeSpan.TicksPerSecond;
        Require(v.DurationSeconds <= max && v.StabilisationSeconds <= max, nameof(v.DurationSeconds));
        Require(v.ReachTimeoutSeconds is null || v.ReachTimeoutSeconds is > 0 and <= max &&
            v.ReachTimeoutSeconds >= v.StabilisationSeconds, nameof(v.ReachTimeoutSeconds));
    }
}
