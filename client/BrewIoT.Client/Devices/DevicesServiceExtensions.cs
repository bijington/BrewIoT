using BrewIoT.Client.Devices.Pages;
using BrewIoT.Client.Devices.ViewModels;
using Refit;

namespace BrewIoT.Client.Devices;

public static class DevicesServiceExtensions
{
    public static IServiceCollection AddDevices(this IServiceCollection services)
    {
        services.AddRefitGeneratedClient<IDeviceApiService>(ApiJsonContext.Default)
            .ConfigureHttpClient((services, client) => services.GetRequiredService<ClientSession>().Configure(client))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        
        Routing.RegisterRoute(nameof(DevicePage), typeof(DevicePage));
        
        return services
            .AddTransient<DeviceListPage>()
            .AddTransient<DevicePage>()
            .AddTransient<DeviceListPageViewModel>()
            .AddTransient<DevicePageViewModel>();
    }
}