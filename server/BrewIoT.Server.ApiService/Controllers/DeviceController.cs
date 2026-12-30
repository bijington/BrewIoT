using BrewIoT.Server.Data.Contexts;
using Microsoft.AspNetCore.Mvc;
using BrewIoT.Shared.Models;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.ApiService.Controllers;

using Device = BrewIoT.Shared.Models.Device;

[Route("[controller]")]
[ApiController]
public class DeviceController : ControllerBase
{
    private readonly BrewContext context;

    public DeviceController(BrewContext context)
    {
        this.context = context;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<Device>>> Get(CancellationToken cancellationToken) =>
        Ok(await context.Devices.Select(LegacyProjections.Device).ToListAsync(cancellationToken));

    [HttpGet("{id}")]
    public async Task<ActionResult<Device>> GetById(int id, CancellationToken cancellationToken)
    {
        var device = await context.Devices.Where(d => d.Id == id)
            .Select(LegacyProjections.Device).SingleOrDefaultAsync(cancellationToken);
        return device is null ? NotFound() : Ok(device);
    }

    [HttpGet("readings/{deviceId}")]
    public async Task<ActionResult<IEnumerable<DeviceReading>>> GetReadings(int deviceId, CancellationToken cancellationToken) =>
        Ok(await context.DeviceReadings.Where(r => r.DeviceId == deviceId)
            .Select(LegacyProjections.Reading).ToListAsync(cancellationToken));

    [HttpGet("latest-reading/{deviceId}")]
    public async Task<ActionResult<DeviceReading>> GetLatestReading(int deviceId, CancellationToken cancellationToken) =>
        Ok(await context.DeviceReadings.Where(r => r.DeviceId == deviceId)
            .OrderByDescending(r => r.Timestamp).Select(LegacyProjections.Reading)
            .FirstOrDefaultAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] Device device, CancellationToken cancellationToken)
    {
        var newDevice = new Data.Models.Device
        {
            Name = device.Name,
            DeviceType = (Data.Models.DeviceType)(int)device.DeviceType
        };

        context.Devices.Add(newDevice);
        await context.SaveChangesAsync(cancellationToken);

        device.Id = newDevice.Id;

        return Ok(device);
    }

    [HttpPut("{id}")]
    public async Task<IActionResult> Update(int id, [FromBody] Device device, CancellationToken cancellationToken)
    {
        var existingDevice = await context.Devices.FindAsync([id], cancellationToken);

        if (existingDevice is null)
        {
            return NotFound();
        }

        existingDevice.Name = device.Name;
        existingDevice.DeviceType = (Data.Models.DeviceType)(int)device.DeviceType;

        await context.SaveChangesAsync(cancellationToken);

        device.Id = id;
        return Ok(device);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var device = await context.Devices.FindAsync([id], cancellationToken);

        if (device is null)
        {
            return NotFound();
        }

        context.Devices.Remove(device);
        await context.SaveChangesAsync(cancellationToken);

        return NoContent();
    }

    [HttpPost("reading/{deviceId}")]
    public async Task<IActionResult> Post(int deviceId, [FromBody] DeviceReading deviceReading, CancellationToken cancellationToken)
    {
        var reading = new Data.Models.DeviceReading
        {
            DeviceId = deviceId,
            Timestamp = deviceReading.Timestamp,
            TargetTemperature = deviceReading.TargetTemperature,
            LiquidTemperature = deviceReading.LiquidTemperature,
            AmbientTemperature = deviceReading.AmbientTemperature
        };

        context.DeviceReadings.Add(reading);
        await context.SaveChangesAsync(cancellationToken);

        deviceReading.Id = reading.Id;
        deviceReading.DeviceId = deviceId;
        return Ok(deviceReading);
    }
}
