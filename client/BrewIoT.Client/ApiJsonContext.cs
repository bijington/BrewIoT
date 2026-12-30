using System.Text.Json;
using System.Text.Json.Serialization;
using BrewIoT.Shared.Models;

namespace BrewIoT.Client;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Devices.Device[]))]
[JsonSerializable(typeof(DeviceReading[]))]
[JsonSerializable(typeof(Recipe[]))]
[JsonSerializable(typeof(Recipe))]
internal partial class ApiJsonContext : JsonSerializerContext
{
}
