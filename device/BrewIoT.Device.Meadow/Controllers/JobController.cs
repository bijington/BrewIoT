using System.Collections.Generic;
using System.Threading.Tasks;
using System;

namespace BrewIoT.Device.Meadow.Controllers;

public class JobController : IController
{
    public static JobStage CurrentJobStage { get; private set; }

    public void Initialize(IReadOnlyDictionary<string, string> settings)
    {

        CurrentJobStage = new JobStage
        {
            Name = "Cold crash",
            TargetTemperature = 2
        };
    }

    public async Task Read()
    {
        await Task.Delay(1000); // Simulate async operation
    }

    public void Write()
    {
    }
}

public sealed class JobStage
    {
        public string Name { get; set; } = string.Empty;

        public double TargetTemperature { get; set; }
    }