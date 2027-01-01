using BrewIoT.Device.Contracts.V1;
using BrewIoT.Device.Core;
using BrewIoT.Device.Runtime;

namespace BrewIoT.Device.Simulator;

internal static class ProfileDemo
{
    public static async Task<int> RunAsync(ControllerSettings? settings = null)
    {
        var clock = new SimulationClock(DateTimeOffset.UnixEpoch);
        var plant = new ThermalPlant(clock);
        var probe = new ProbeBuffer(settings?.Sensor.CalibrationOffsetC ?? 0);
        TemperatureSample? ReadPlant() => plant.TryReadLatest(out var value) ? value : null;
        probe.Capture(ReadPlant);
        var controller = new LocalController(clock, probe, plant, new DirectionalRegulator(
            settings?.Heating ?? new OutputSettings { Mode = OutputMode.Pwm, Kp = 1, Ki = 0.001 },
            settings?.Cooling ?? new OutputSettings { Mode = OutputMode.OnOff, DifferentialC = 0.2 }),
            new SimulatedWatchdog(clock), settings?.CreateLimits() ??
                new ControlLimits(-5, 40, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(25),
                    TimeSpan.Zero, TimeSpan.Zero, 1, 1));
        var command = new StartJobCommand(1, "startJob", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, clock.UtcNow, clock.UtcNow.AddMinutes(1),
            [
                new(1, "Primary", "fermentation", 19, 0.5m, "auto", "fromTarget", 600, 60, 3600),
                new(2, "Rest", "conditioning", 21, 0.5m, "heat", "fromTarget", 600, 60, 7200),
                new(3, "Chill", "coldCrash", 15, 0.5m, "cool", "fromTarget", 600, 60, 21600)
            ]);
        await using var runner = await ProfileRunner.OpenAsync(command.DeviceId, 1, controller, new MemoryStateStore());
        if (!await runner.StartAsync(command))
        {
            Console.Error.WriteLine($"Profile start rejected. Controller fault: {controller.Fault}");
            return 1;
        }
        (int, JobPhase)? last = null;
        for (var tick = 0; tick < 3600; tick++)
        {
            var status = runner.Status;
            if (last != (status.StageNumber, status.Phase))
            {
                probe.TryReadLatest(out var measured);
                Console.WriteLine($"{clock.MonotonicElapsed}  {status.StageNumber}. {status.Stage!.Name}  " +
                    $"{status.Phase}  liquid {plant.LiquidC:F2} °C  probe {measured.Celsius:F2} °C  target {status.Stage.TargetC} °C  fan {(plant.Demand.FanRequested ? "on" : "off")}");
                last = (status.StageNumber, status.Phase);
            }
            if (status.Phase == JobPhase.Completed && plant.Demand.SignedFraction == 0)
                return await runner.FlushAsync() ? 0 : 1;
            if (status.Phase == JobPhase.Faulted)
            {
                Console.Error.WriteLine($"Profile stopped. Controller fault: {controller.Fault}");
                return 1;
            }
            // Pace virtual time so a fast simulation cannot outrun the checkpoint worker.
            // Only the demo waits. The control loop itself never waits for storage.
            if (tick % 6 == 0 && !await runner.FlushAsync()) return 1;
            clock.Advance(TimeSpan.FromSeconds(10));
            probe.Capture(ReadPlant);
            runner.Tick();
        }
        return 1;
    }
}
