using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using BrewIoT.Device.Core;
using BrewIoT.Device.Contracts.V1;

namespace BrewIoT.Device.Runtime;

internal sealed record Receipt(string Fingerprint, DateTimeOffset Expires, Acknowledgement Outcome);

internal sealed record Checkpoint(int Version, byte[] Command, JobPhase Phase, int Index,
    long HeldTicks, long SeekingTicks, JobFailure Failure,
    Receipt[]? Receipts = null, DeviceEvent[]? Events = null, ConfigurePolicyCommand? Policy = null, ControlFault? Fault = null)
{
    public byte[] Encode()
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(this, CheckpointJson.Default.Checkpoint);
        // Detect accidental corruption. Storage is local and must remain operator protected.
        return [.. SHA256.HashData(body), .. body];
    }

    public static Checkpoint Decode(ReadOnlySpan<byte> data)
    {
        if (data.Length is <= 32 or > FileStateStore.MaxBytes ||
            !data[..32].SequenceEqual(SHA256.HashData(data[32..])))
            throw new InvalidDataException("Damaged job checkpoint.");
        var record = JsonSerializer.Deserialize(data[32..], CheckpointJson.Default.Checkpoint);
        if (record is not { Version: 1 } || !Enum.IsDefined(record.Phase) || !Enum.IsDefined(record.Failure) ||
            (record.Phase == JobPhase.Idle) != (record.Command.Length == 0) || (record.Phase == JobPhase.Faulted) != (record.Failure != JobFailure.None))
            throw new InvalidDataException("Invalid checkpoint state.");
        return record;
    }
}

[JsonSourceGenerationOptions(UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(Checkpoint))]
internal partial class CheckpointJson : JsonSerializerContext;

// One writer per device. Stage and flush on the same filesystem before replacing the prior file.
public sealed class FileStateStore(string path) : IDeviceStateStore
{
    internal const int MaxBytes = 131072;
    readonly string file = Path.GetFullPath(path);

    public async Task<byte[]?> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 4096, true);
            if (stream.Length is <= 0 or > MaxBytes) throw new InvalidDataException("Invalid checkpoint size.");
            var data = new byte[stream.Length];
            await stream.ReadExactlyAsync(data, cancellationToken);
            return data;
        }
        catch (FileNotFoundException) { return null; }
    }

    public async Task ReplaceAsync(ReadOnlyMemory<byte> checkpoint, CancellationToken cancellationToken)
    {
        if (checkpoint.Length is <= 0 or > MaxBytes) throw new ArgumentException("Invalid checkpoint size.");
        var temp = file + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
        {
            await stream.WriteAsync(checkpoint, cancellationToken);
            stream.Flush(flushToDisk: true);
        }
        cancellationToken.ThrowIfCancellationRequested();
        File.Move(temp, file, overwrite: true);
    }
}
