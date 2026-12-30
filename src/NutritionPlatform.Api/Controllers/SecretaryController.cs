using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using NutritionPlatform.Application.Reception;

namespace NutritionPlatform.Api.Controllers;

[ApiController, Route("api/secretary"), EnableRateLimiting("accounts")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SecretaryController(IReception service) : ControllerBase
{
    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, await action()); }
        catch (ReceptionError error) { return StatusCode(error.Status, new { error = error.Message }); }
    }

    [Authorize(Policy = "Doctor"), HttpPost("/api/secretaries")]
    public Task<ActionResult<SecretaryCreated>> AddSecretary(SecretaryRequest input, CancellationToken ct) =>
        Run(() => service.AddSecretary(input, ct), 201);

    [Authorize(Policy = "Secretary"), HttpGet("dashboard")]
    public Task<ActionResult<Counts>> Dashboard(CancellationToken ct) =>
        Run(() => service.Dashboard(ct));

    [Authorize(Policy = "Secretary"), HttpGet("intakes")]
    public Task<ActionResult<Card[]>> Search(CancellationToken ct, [FromQuery] string? q = null,
        int page = 1, int pageSize = 50) => Run(() => service.Search(q, page, pageSize, ct));

    [Authorize(Policy = "Secretary"), HttpPost("intakes")]
    public Task<ActionResult<Card>> Register(IntakeRequest input, CancellationToken ct) =>
        Run(() => service.Register(input, ct), 201);

    [Authorize(Policy = "Secretary"), HttpPost("intakes/{id:guid}/reissue-code")]
    public Task<ActionResult<Card>> Reissue(Guid id, CancellationToken ct) =>
        Run(() => service.Reissue(id, ct));
}
