using BrewIoT.Server.Data.Contexts;
using BrewIoT.Shared.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace BrewIoT.Server.ApiService.Controllers;

[Route("[controller]")]
[ApiController]
public class JobController(BrewContext context) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Job>>> Get(CancellationToken cancellationToken) =>
        Ok(await context.Jobs.Select(LegacyProjections.Job).ToListAsync(cancellationToken));

    [HttpGet("stage/{deviceId}")]
    public async Task<ActionResult<JobStage>> GetStage(int deviceId, CancellationToken cancellationToken) =>
        Ok(await context.JobStages
            .Where(stage => stage.Job.DeviceId == deviceId && stage.Status == Data.Models.JobStageStatus.InProgress)
            .Select(LegacyProjections.Stage).FirstOrDefaultAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> Post([FromBody] Job job, CancellationToken cancellationToken)
    {
        if (job.Device is not { Id: > 0 } || job.Recipe is not { Id: > 0 })
            return BadRequest();

        var recorded = await LegacyJobRecorder.TryRecordAsync(context, job.Device.Id, job.Recipe.Id, cancellationToken);
        return recorded is null ? BadRequest() : Ok(recorded);
    }
}
