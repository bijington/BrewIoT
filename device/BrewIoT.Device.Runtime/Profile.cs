using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;

namespace BrewIoT.Device.Runtime;

internal sealed class Profile
{
    public StartJobCommand Command { get; }
    public byte[] Payload { get; }

    public Profile(byte[] payload, Guid device, int policyRevision, ControlLimits limits)
    {
        Payload = payload;
        Command = StartJobWire.Decode(payload);
        if (Command.DeviceId != device || Command.DevicePolicyRevision != policyRevision)
            throw new InvalidDataException("Device or applied policy mismatch.");
        foreach (var step in Command.Steps)
        {
            if ((double)step.TargetC <= limits.MinimumC || (double)step.TargetC >= limits.MaximumC ||
                step.ControlMode != "cool" && limits.HeatLimit == 0 ||
                step.ControlMode != "heat" && limits.CoolLimit == 0)
                throw new InvalidDataException("Unsupported target or actuator.");
            if (step.ReachTimeoutSeconds < step.StabilisationSeconds)
                throw new InvalidDataException("Reach timeout shorter than stabilisation.");
            Timer(step);
        }
    }

    static TimeSpan Seconds(long seconds)
    {
        if (seconds > long.MaxValue / TimeSpan.TicksPerSecond)
            throw new InvalidDataException("Stage duration exceeds monotonic range.");
        return TimeSpan.FromTicks(seconds * TimeSpan.TicksPerSecond);
    }

    public static StageTimer Timer(FermentationStep step, long held = 0, long seeking = 0) =>
        new(Seconds(step.DurationSeconds), Seconds(step.StabilisationSeconds),
            step.ReachTimeoutSeconds is long timeout ? Seconds(timeout) : null,
            step.TimingMode == "fromTarget", TimeSpan.FromTicks(held), TimeSpan.FromTicks(seeking));
}
