using System.Text.Json;
using System.Text.Json.Serialization;

namespace BrewIoT.Device.Contracts.V1;

internal sealed class UtcInstantConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        var text = reader.GetString();
        if (text is null || !(text.EndsWith('Z') || text.EndsWith("+00:00", StringComparison.Ordinal)) ||
            !reader.TryGetDateTimeOffset(out var value))
            throw new JsonException("Expected an explicit UTC timestamp.");
        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options)
    {
        if (value.Offset != TimeSpan.Zero)
            throw new JsonException("Expected UTC.");
        writer.WriteStringValue(value.UtcDateTime);
    }
}

internal sealed class CelsiusConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        // Reject excess digits before decimal parsing can round them away.
        var raw = reader.ValueSpan;
        int point = raw.IndexOf((byte)'.');
        if (reader.TokenType != JsonTokenType.Number || raw.IndexOfAny((byte)'e', (byte)'E') >= 0 ||
            (point >= 0 && raw.Length - point > 4) || !reader.TryGetDecimal(out var value))
            throw new JsonException("Expected fixed-point degrees Celsius.");
        return Check(value);
    }

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(decimal.Round(Check(value), 3));

    private static decimal Check(decimal value)
    {
        if (value < int.MinValue / 1000m || value > int.MaxValue / 1000m || decimal.Round(value, 3) != value)
            throw new JsonException("Temperature must fit signed 32-bit milli-Celsius.");
        return value;
    }
}
