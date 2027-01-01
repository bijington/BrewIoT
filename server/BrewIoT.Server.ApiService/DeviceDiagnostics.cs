using System.Diagnostics;
using System.Diagnostics.Metrics;
using BrewIoT.Device.Contracts.V1;

namespace BrewIoT.Server.ApiService;

internal static class DeviceDiagnostics
{
    const string Name = "BrewIoT.Devices";
    static readonly ActivitySource Source = new(Name);
    static readonly Meter Meter = new(Name);
    static readonly Counter<long> Reports = Meter.CreateCounter<long>("brewiot.device.reports");
    static readonly Histogram<double> Lag = Meter.CreateHistogram<double>("brewiot.device.lag", "s");
    static readonly Counter<long> Trips = Meter.CreateCounter<long>("brewiot.device.safety_trips");
    static readonly Counter<long> Faults = Meter.CreateCounter<long>("brewiot.device.fault_samples");
    internal static readonly Counter<long> Errors = Meter.CreateCounter<long>("brewiot.mqtt.errors");
    internal static readonly Counter<long> Connections = Meter.CreateCounter<long>("brewiot.mqtt.connections");
    internal static readonly Counter<long> Dropped = Meter.CreateCounter<long>("brewiot.telemetry.dropped");
    internal static readonly Gauge<int> Active = Meter.CreateGauge<int>("brewiot.device.active");

    internal static Activity? Start(IDeviceMessage message)
    {
        var span = message is IDeviceCommand
            ? Source.StartActivity("mqtt.publish", ActivityKind.Producer)
            : Source.StartActivity("mqtt.receive", ActivityKind.Consumer);
        span?.SetTag("brewiot.device.id", message.DeviceId)
            .SetTag("brewiot.job.id", Job(message))
            .SetTag("brewiot.command.id", Command(message))
            .SetTag("brewiot.message", message.GetType().Name);
        return span;
    }

    static Guid? Job(IDeviceMessage message) => message switch
    {
        DeviceState s => s.JobId, DeviceEvent e => e.JobId, Telemetry t => t.JobId,
        Acknowledgement a => a.JobId, StartJobCommand s => s.JobId, ControlCommand c => c.JobId, _ => null
    };

    static Guid? Command(IDeviceMessage message) => message switch
    {
        Acknowledgement a => a.CommandId, IDeviceCommand c => c.CommandId, _ => null
    };

    internal static void Committed(IDeviceMessage message, DateTimeOffset now, ILogger logger)
    {
        var kind = new KeyValuePair<string, object?>("kind", message.GetType().Name);
        Reports.Add(1, kind);
        DateTimeOffset? stamp = message switch
        {
            DeviceState s => s.Timestamp, DeviceEvent e => e.Timestamp, Telemetry t => t.SampledUtc,
            Acknowledgement a => a.Timestamp, DeviceHeartbeat h => h.Timestamp, _ => null
        };
        if (stamp != null) Lag.Record((now - stamp.Value).TotalSeconds, kind);
        if (message is DeviceEvent { EventType: "safetyTrip" }) Trips.Add(1);
        if (message is Telemetry { FaultFlags: not 0 }) Faults.Add(1);
        if (message is DeviceEvent or Acknowledgement or DeviceState)
        {
            var outcome = message switch
            {
                DeviceState s => s.Status, Acknowledgement a => a.Accepted ? "accepted" : "rejected",
                DeviceEvent { EventType: "safetyTrip" } => "safetyTrip", _ => "event"
            };
            logger.LogInformation("Device report {Kind} {Outcome} device {DeviceId} job {JobId} command {CommandId}",
                kind.Value, outcome, message.DeviceId, Job(message), Command(message));
        }
    }
}
