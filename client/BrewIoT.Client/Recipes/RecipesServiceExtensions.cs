using BrewIoT.Client.Recipes.Pages;

namespace BrewIoT.Client.Recipes;

public static class RecipesServiceExtensions
{
    public static IServiceCollection AddRecipes(this IServiceCollection services) =>
        services.AddTransient<RecipeListPage>();
}
