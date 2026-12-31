using Device = BrewIoT.Shared.Models.Device;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrewIoT.Shared.Models;

namespace BrewIoT.Client;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Device[]))]
[JsonSerializable(typeof(DeviceReading[]))]
internal partial class ApiJsonContext : JsonSerializerContext
{
}
