using BrewIoT.Device.Core;

namespace BrewIoT.Device.Runtime;

// One producer samples outside the regulator. A slow conversion cannot block TryReadLatest.
public sealed class ProbeBuffer : ITemperatureSensor
{
    readonly double offsetC;
    Reading? latest;
    sealed record Reading(TemperatureSample Sample);

    public ProbeBuffer(double offsetC)
    {
        if (!double.IsFinite(offsetC)) throw new ArgumentOutOfRangeException(nameof(offsetC));
        this.offsetC = offsetC;
    }

    // A missing reading or a converter fault must invalidate the previous sample immediately.
    public void Capture(Func<TemperatureSample?> read)
    {
        Reading? next = null;
        try
        {
            if (read() is not TemperatureSample raw) return;
            var corrected = raw.Celsius + offsetC;
            if (double.IsFinite(corrected))
                next = new Reading(new TemperatureSample(corrected, raw.SampledAt));
        }
        finally
        {
            Volatile.Write(ref latest, next);
        }
    }

    public bool TryReadLatest(out TemperatureSample sample)
    {
        var reading = Volatile.Read(ref latest);
        sample = reading?.Sample ?? default;
        return reading is not null;
    }
}
