using System.Text;
using System.Text.Json;
using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using BrewIoT.Shared.Models.Http.V1;
using Xunit;

namespace BrewIoT.Contracts.Tests;

public class ContractTests
{
    private static readonly Guid DeviceId = Guid.Parse("12121212-1111-1111-1111-111111111111");
    private static readonly Guid BatchId = Guid.Parse("23232323-2222-2222-2222-222222222222");
    private static readonly DateTimeOffset Issued = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly FermentationStep Step =
        new(1, "Chill", "coldCrash", -0.125m, 0.5m, "cool", "fromTarget", 86400, 60);

    private static StartJobCommand Command() => new(1, "startJob",
        Guid.NewGuid(), DeviceId, Guid.NewGuid(), BatchId, Guid.NewGuid(), Guid.NewGuid(),
        2, Issued, Issued.AddMinutes(1), [Step]);

    [Fact]
    public void HttpStartContainsOnlySelection()
    {
        var request = new StartJobRequest(DeviceId, BatchId);
        var json = JsonSerializer.Serialize(request, JobJson.Default.StartJobRequest);
        Assert.Equal($$"""{"deviceId":"{{DeviceId}}","batchId":"{{BatchId}}"}""", json);
        var decoded = JobJson.ReadStart(Encoding.UTF8.GetBytes(json));
        Assert.Equal(DeviceId, decoded.DeviceId);
        Assert.Equal(BatchId, decoded.BatchId);

        foreach (var extra in new[] { "steps", "deviceId", "recipeVersionId", "policyRevision" })
        {
            var invalid = json.Insert(1, $"\"{extra}\":\"{DeviceId}\",");
            Assert.Throws<JsonException>(() => JobJson.ReadStart(Encoding.UTF8.GetBytes(invalid)));
        }
        Assert.Throws<JsonException>(() => JobJson.ReadStart(new byte[1025]));
        Assert.Throws<JsonException>(() => JobJson.ReadStart("null"u8));
        Assert.Throws<JsonException>(() => JobJson.ReadStart("{}"u8));
        Assert.Throws<JsonException>(() => new StartJobRequest(Guid.Empty, BatchId));
    }

    [Fact]
    public void ReceiptAndErrorRoundTripWithoutImplyingExecution()
    {
        var receipt = new JobReceipt(Guid.NewGuid(), Guid.NewGuid());
        var json = JsonSerializer.Serialize(receipt, JobJson.Default.JobReceipt);
        Assert.DoesNotContain("running", json);
        Assert.Equal(receipt.CommandId, JsonSerializer.Deserialize(json, JobJson.Default.JobReceipt)!.CommandId);
        var error = new ApiError("invalidSelection", "Select a batch.", "batchId");
        var message = JsonSerializer.Serialize(error, JobJson.Default.ApiError);
        Assert.Equal(error.Field, JsonSerializer.Deserialize(message, JobJson.Default.ApiError)!.Field);
        Assert.Throws<JsonException>(() => new ApiError("bad", new string('a', 501)));
    }

    [Fact]
    public void ExecutableSnapshotHasStableNamesUnitsAndUtc()
    {
        var command = Command();
        var bytes = StartJobWire.Encode(command);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"issuedAtUtc\":\"2026-12-30T12:00:00Z\"", text);
        Assert.Contains("\"targetC\":-0.125", text);
        Assert.Contains("\"durationSeconds\":86400", text);
        var decoded = StartJobWire.Decode(bytes);
        Assert.Equal(command.CommandId, decoded.CommandId);
        Assert.Equal(Step, Assert.Single(decoded.Steps));
        Assert.Equal(bytes, StartJobWire.Encode(decoded));
        Assert.Throws<NotSupportedException>(() => ((IList<FermentationStep>)decoded.Steps).Clear());
    }

    [Fact]
    public void AllowOnlyTheThreeExecutablePhasesInOrder()
    {
        FermentationStep[] steps =
        [
            Step with { Phase = "fermentation", TargetC = 19m, ControlMode = "auto" },
            Step with { Order = 2, Phase = "conditioning", TargetC = 21m, ControlMode = "heat" },
            Step with { Order = 3, TimingMode = "fromStageStart" }
        ];
        var encoded = StartJobWire.Encode(Command() with { Steps = steps });
        Assert.Equal(steps, StartJobWire.Decode(encoded).Steps);
        steps[1] = steps[1] with { Order = 1 };
        Assert.Throws<JsonException>(() => StartJobWire.Encode(Command() with { Steps = steps }));
    }

    [Theory]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":2")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1")]
    [InlineData("\"schemaVersion\":1", "\"ingredients\":[],\"schemaVersion\":1")]
    [InlineData("\"startJob\"", "\"setRelay\"")]
    [InlineData("\"coldCrash\"", "\"mash\"")]
    [InlineData("\"coldCrash\"", "\"boil\"")]
    [InlineData("\"cool\"", "1")]
    [InlineData("\"cool\"", "\"Cool\"")]
    [InlineData("fromTarget", "unknown")]
    [InlineData("\"steps\":[", "\"steps\":[null,")]
    [InlineData("\"devicePolicyRevision\":2", "\"devicePolicyRevision\":0")]
    [InlineData("12:00:00Z", "12:00:00")]
    [InlineData("12:00:00Z", "12:00:00+01:00")]
    [InlineData("12:01:00Z", "12:00:00Z")]
    [InlineData("-0.125", "-0.1251")]
    [InlineData("-0.125", "1e-30")]
    [InlineData("-0.125", "2147483.648")]
    [InlineData("-0.125", "NaN")]
    [InlineData("\"order\":1", "\"order\":2")]
    [InlineData("\"durationSeconds\":86400", "\"durationSeconds\":0")]
    [InlineData("\"stabilisationSeconds\":60", "\"stabilisationSeconds\":-1")]
    [InlineData("\"toleranceC\":0.5", "\"toleranceC\":0")]
    public void RejectMalformedWireData(string original, string replacement)
    {
        var text = Encoding.UTF8.GetString(StartJobWire.Encode(Command()));
        Assert.Contains(original, text);
        var bytes = Encoding.UTF8.GetBytes(text.Replace(original, replacement));
        Assert.Throws<JsonException>(() => StartJobWire.Decode(bytes));
    }

    [Fact]
    public void RejectInvalidOutgoingCommandsAndBoundInputBeforeParsing()
    {
        var command = Command();
        Assert.Throws<JsonException>(() => StartJobWire.Encode(command with { Steps = [] }));
        Assert.Throws<JsonException>(() => StartJobWire.Encode(command with { DeviceId = Guid.Empty }));
        Assert.Throws<JsonException>(() => StartJobWire.Encode(command with { IssuedAtUtc = Issued.ToOffset(TimeSpan.FromHours(1)) }));
        Assert.Throws<JsonException>(() => StartJobWire.Encode(command with { Steps = [Step with { TargetC = 1.0001m }] }));
        Assert.Throws<JsonException>(() => StartJobWire.Encode(command with { Steps = [Step with { Name = new string('x', 201) }] }));
        var steps = Enumerable.Range(1, StartJobWire.MaxSteps).Select(i => Step with { Order = i }).ToArray();
        Assert.Equal(steps.Length, StartJobWire.Decode(StartJobWire.Encode(command with { Steps = steps })).Steps.Count);
        Assert.Throws<JsonException>(() => StartJobWire.Encode(command with { Steps = [.. steps, Step with { Order = StartJobWire.MaxSteps + 1 }] }));
        var json = StartJobWire.Encode(command);
        var padded = Encoding.UTF8.GetString(json).PadRight(StartJobWire.MaxBytes + 1);
        Assert.Throws<JsonException>(() => StartJobWire.Decode(Encoding.UTF8.GetBytes(padded)));
    }

    [Fact]
    public void LocalThermalDemandDefaultsToZeroAndRejectsOverdrive()
    {
        Assert.Equal(0m, default(ThermalDemand).SignedFraction);
        Assert.Equal(-1m, new ThermalDemand(-1m).SignedFraction);
        Assert.Throws<ArgumentOutOfRangeException>(() => new ThermalDemand(1.01m));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ThermalDemand(-1.01m));
    }
}
