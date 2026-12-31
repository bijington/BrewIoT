using BrewIoT.Client.Recipes.Pages;
using BrewIoT.Client.Recipes.ViewModels;
using Refit;

namespace BrewIoT.Client.Recipes;

public static class RecipesServiceExtensions
{
    public static IServiceCollection AddRecipes(this IServiceCollection services)
    {
        services.AddRefitGeneratedClient<IRecipeApiService>(ApiJsonContext.Default)
            .ConfigureHttpClient((services, client) => services.GetRequiredService<ClientSession>().Configure(client))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        
        Routing.RegisterRoute(nameof(RecipePage), typeof(RecipePage));
        
        return services
            .AddTransient<RecipeListPage>()
            .AddTransient<RecipeListPageViewModel>()
            .AddTransient<RecipePage>()
            .AddTransient<RecipePageViewModel>();
    }
}