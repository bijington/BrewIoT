using Device = BrewIoT.Shared.Models.Device;
using BrewIoT.Shared.Models;
using Refit;

namespace BrewIoT.Client.Devices;

public interface IDeviceApiService
{
    [Get("/device")]
    Task<Device[]> GetDevices();
    
    [Get("/device/readings/{deviceId}")]
    Task<DeviceReading[]> GetDeviceReadings(int deviceId);
}
