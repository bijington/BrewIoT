using System.Device.Spi;
using BrewIoT.Device.Runtime;
using Xunit;

namespace BrewIoT.Device.Pi.Tests;

public sealed class ProbeDiagnosticTests
{
    static ControllerSettings Settings() => new(new Max31865Settings("Pt100", 3, 430, 1, 2, 50, 0.25),
        new(), new(), 0, 0, new(-5, 40, 5, 10));

    [Theory]
    [InlineData("Pt100", 2, 430, 50)]
    [InlineData("Pt100", 3, 400, 60)]
    [InlineData("Pt100", 4, 430, 60)]
    [InlineData("Pt1000", 2, 4300, 60)]
    [InlineData("Pt1000", 3, 4300, 50)]
    [InlineData("Pt1000", 4, 4000, 50)]
    public void ReadsCalibratedTemperature(string probe, int wires, int reference, int filter)
    {
        var settings = Settings();
        var sensor = ((Max31865Settings)settings.Sensor) with { Probe = probe, WireCount = wires, ReferenceResistanceOhms = reference, FilterHz = filter };
        // Approximate RTD resistance at 20 °C for each nominal resistance.
        var resistance = probe == "Pt100" ? 107.79 : 1077.9;
        var spi = new FakeSpi { Code = (int)Math.Round(32768 * resistance / reference) };
        var result = ProbeDiagnostic.Read(settings with { Sensor = sensor }, connection =>
        {
            Assert.Equal(1, connection.BusId);
            Assert.Equal(2, connection.ChipSelectLine);
            Assert.Equal(SpiMode.Mode1, connection.Mode);
            return spi;
        }, TimeProvider.System);
        Assert.InRange(result, 20.20, 20.30);
        Assert.Equal(wires == 3, (spi.Config & 0x10) != 0);
        Assert.Equal(filter == 50, (spi.Config & 1) != 0);
        Assert.Equal(0, spi.Config & 0x80);
        Assert.True(spi.Closed);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(8)]
    [InlineData(16)]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(128)]
    public void RejectsEveryFaultFlag(byte fault)
    {
        var spi = new FakeSpi { Fault = fault };
        Assert.Throws<InvalidDataException>(() => ProbeDiagnostic.Read(Settings(), _ => spi, TimeProvider.System));
        Assert.True(spi.Closed);
    }

    [Fact]
    public void RejectsEnabledOutputsAndBadFilterBeforeOpeningSpi()
    {
        var settings = Settings();
        SpiDevice Unexpected(SpiConnectionSettings _) => throw new Xunit.Sdk.XunitException("Unexpected SPI access");
        Assert.Throws<ArgumentException>(() => ProbeDiagnostic.Read(settings with
            { Sensor = ((Max31865Settings)settings.Sensor) with { FilterHz = 45 } }, Unexpected, TimeProvider.System));
        settings.Cooling.Mode = Core.OutputMode.OnOff;
        Assert.Throws<InvalidOperationException>(() => ProbeDiagnostic.Read(settings, Unexpected, TimeProvider.System));
    }

    [Fact]
    public void RejectsStaleAndOutOfRangeConversions()
    {
        Assert.Throws<InvalidDataException>(() => ProbeDiagnostic.Read(Settings(), _ => new FakeSpi(), new SlowClock()));
        Assert.Throws<InvalidDataException>(() => ProbeDiagnostic.Read(Settings(), _ => new FakeSpi { Code = 0 }, TimeProvider.System));
    }

    [Fact]
    public void RejectsIncompleteConversionAndRtdFaultBit()
    {
        Assert.Throws<InvalidDataException>(() => ProbeDiagnostic.Read(Settings(),
            _ => new FakeSpi { Busy = true }, TimeProvider.System));
        Assert.Throws<InvalidDataException>(() => ProbeDiagnostic.Read(Settings(),
            _ => new FakeSpi { RtdFault = true }, TimeProvider.System));
    }

    [Fact]
    public void SpiErrorsPropagateAndReleaseDevice()
    {
        var spi = new FakeSpi { FailRead = true };
        Assert.Throws<IOException>(() => ProbeDiagnostic.Read(Settings(), _ => spi, TimeProvider.System));
        Assert.True(spi.Closed);
    }

    sealed class SlowClock : TimeProvider
    {
        long ticks;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => ticks += 5;
    }

    sealed class FakeSpi : SpiDevice
    {
        public int Code { get; init; } = 8214;
        public bool Busy { get; init; }
        public bool RtdFault { get; init; }
        public bool FailRead { get; init; }
        public byte Fault { get; init; }
        public byte Config { get; private set; }
        public bool Closed { get; private set; }
        public override SpiConnectionSettings ConnectionSettings { get; } = new(1, 2);
        public override void Read(Span<byte> buffer) => throw new NotSupportedException();

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Assert.Equal(0x80, buffer[0]);
            Config = (byte)(buffer[1] & ~0x22); // One-shot and fault-clear bits self-clear.
        }

        public override void TransferFullDuplex(ReadOnlySpan<byte> writeBuffer, Span<byte> readBuffer)
        {
            switch (writeBuffer[0])
            {
                case 0 when readBuffer.Length == 4:
                    readBuffer[1] = (byte)(Config | (Busy ? 0x20 : 0));
                    readBuffer[2] = (byte)(Code >> 7);
                    readBuffer[3] = (byte)((Code << 1) | (RtdFault ? 1 : 0));
                    break;
                case 0: readBuffer[1] = Config; break;
                case 1:
                    if (FailRead) throw new IOException("SPI read failed");
                    Assert.NotEqual(0, Config & 0x80);
                    readBuffer[1] = (byte)(Code >> 7);
                    readBuffer[2] = (byte)(Code << 1);
                    break;
                case 7: readBuffer[1] = Fault; break;
                default: throw new NotSupportedException();
            }
        }

        protected override void Dispose(bool disposing) => Closed = true;
    }
}
