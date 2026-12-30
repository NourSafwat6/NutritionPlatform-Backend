using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NutritionPlatform.Application.Templates;

namespace NutritionPlatform.Api.Controllers;

[ApiController, Authorize(Roles = "Doctor,Secretary"), Route("api/doctor/plan-templates")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TemplatesController(ITemplates service) : ControllerBase
{
    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, await action()); }
        catch (TemplateError error) { return StatusCode(error.Status, new { error = error.Message }); }
    }

    [HttpGet]
    public Task<ActionResult<TemplateCard[]>> List(CancellationToken ct) => Run(() => service.List(ct));

    [HttpGet("suggested")]
    public Task<ActionResult<TemplateCard?>> Suggested([FromQuery] string goal, CancellationToken ct) =>
        Run(() => service.Suggest(goal, ct));

    [HttpGet("{id}"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplatePreview>> Get(string id, CancellationToken ct) => Run(() => service.Get(id, ct));

    [HttpPost, Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplateCard>> Create(TemplateInput input, CancellationToken ct) =>
        Run(() => service.Save(null, null, input, ct), 201);

    [HttpPut("{id}"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplateCard>> Edit(string id, [FromHeader(Name = "X-Version")] string version,
        TemplateInput input, CancellationToken ct) => Run(() => service.Save(id, version, input, ct));

    [HttpPost("{id}/clone"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplateCard>> Clone(string id, [FromHeader(Name = "X-Version")] string version, CancellationToken ct) =>
        Run(() => service.Change(id, version, TemplateAction.Clone, ct), 201);

    [HttpPost("{id}/publish"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplateCard>> Publish(string id, [FromHeader(Name = "X-Version")] string version, CancellationToken ct) =>
        Run(() => service.Change(id, version, TemplateAction.Publish, ct));

    [HttpPost("{id}/unpublish"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplateCard>> Unpublish(string id, [FromHeader(Name = "X-Version")] string version, CancellationToken ct) =>
        Run(() => service.Change(id, version, TemplateAction.Unpublish, ct));

    [HttpDelete("{id}"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<TemplateCard>> Archive(string id, [FromHeader(Name = "X-Version")] string version, CancellationToken ct) =>
        Run(() => service.Change(id, version, TemplateAction.Archive, ct));
}
