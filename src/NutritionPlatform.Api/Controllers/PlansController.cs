using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NutritionPlatform.Application.Plans;

namespace NutritionPlatform.Api.Controllers;

[ApiController, Authorize, Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PlansController(IPlans plans) : ControllerBase
{
    private const string Doctor = "doctor/patients/{id:guid}/plan";
    private const string Me = "patients/me/plan";
    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action)
    {
        try { return Ok(await action()); }
        catch (PlanError e) { return StatusCode(e.Status, new { error = e.Message }); }
    }

    [HttpGet(Doctor), Authorize(Policy = "Doctor")]
    public Task<ActionResult<PlanEditor>> Editor(Guid id, CancellationToken ct) => Run(() => plans.Editor(id, ct));

    [HttpPut(Doctor), Authorize(Policy = "Doctor")]
    public Task<ActionResult<PlanEditor>> Save(Guid id, PlanSave input, CancellationToken ct) =>
        Run(() => plans.Save(id, input, ct));

    [HttpGet(Doctor + "/history"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<RevisionView[]>> History(Guid id, CancellationToken ct) => Run(() => plans.History(id, ct));

    [HttpGet(Doctor + "/blocks/{block:int}"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<BlockView>> Preview(Guid id, int block, CancellationToken ct) =>
        Run(() => plans.Block(id, block, ct));

    [HttpGet(Me), Authorize(Policy = "Patient")]
    public Task<ActionResult<ProgramView>> Summary(CancellationToken ct) => Run(() => plans.Summary(ct));

    [HttpGet(Me + "/today"), Authorize(Policy = "Patient")]
    public Task<ActionResult<DayView>> Today(CancellationToken ct) => Run(() => plans.Day(null, ct));

    [HttpGet(Me + "/days/{day:int}"), Authorize(Policy = "Patient")]
    public Task<ActionResult<DayView>> Day(int day, CancellationToken ct) => Run(() => plans.Day(day, ct));

    [HttpGet(Me + "/blocks/{block:int}"), Authorize(Policy = "Patient")]
    public Task<ActionResult<BlockView>> Block(int block, CancellationToken ct) => Run(() => plans.Block(null, block, ct));

    [HttpPost(Doctor + "/images"), Authorize(Policy = "Doctor"), RequestSizeLimit(6 * 1024 * 1024)]
    public Task<ActionResult<PlanImage>> Upload(Guid id, IFormFile file, CancellationToken ct) =>
        Run(async () =>
        {
            if (file.Length is <= 0 or > 5242880) throw new PlanError(400, "invalid_image_size");
            using var stream = new MemoryStream();
            await file.CopyToAsync(stream, ct);
            return await plans.Upload(id, stream.ToArray(), ct);
        });

    [HttpGet("plan-images/{id:guid}/{key:guid}"), Authorize(Roles = "Doctor,Patient")]
    public async Task<IActionResult> Image(Guid id, Guid key, CancellationToken ct)
    {
        try
        {
            var data = await plans.Image(id, key, ct);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
            return File(data.Bytes, data.Type);
        }
        catch (PlanError e) { return StatusCode(e.Status, new { error = e.Message }); }
    }
}
