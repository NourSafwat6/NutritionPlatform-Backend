using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NutritionPlatform.Application.Foods;

namespace NutritionPlatform.Api.Controllers;

[ApiController, Authorize(Roles = "Doctor,Secretary,Patient"), Route("api")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FoodsController(IFoodLibrary library) : ControllerBase
{
    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action, int status = 200)
    {
        try { return StatusCode(status, await action()); }
        catch (FoodError error) { return StatusCode(error.Status, new { error = error.Message }); }
    }

    [HttpGet("foods")]
    public Task<ActionResult<FoodInput[]>> Search(CancellationToken ct, string? q = null,
        string? category = null, Guid? forPatientId = null) =>
        Run(() => library.Search(q, category, forPatientId, ct));

    [HttpGet("foods/categories")]
    public Task<ActionResult<CategoryItem[]>> Categories(CancellationToken ct) =>
        Run(() => library.Categories(ct));

    [HttpGet("foods/{id}"), Authorize(Roles = "Doctor,Patient")]
    public Task<ActionResult<FoodInput>> Get(string id, CancellationToken ct) =>
        Run(() => library.Get(id, ct));

    [HttpPost("foods/calculate"), Authorize(Roles = "Doctor,Patient")]
    public Task<ActionResult<Portion>> Calculate(PortionRequest input, CancellationToken ct) =>
        Run(async () => FoodRules.Calculate(await library.Get(input.Id, ct), input.Grams));

    [HttpPost("doctor/foods"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<FoodInput>> Create(FoodInput input, CancellationToken ct) =>
        Run(() => library.Create(input, ct), 201);

    [HttpPut("doctor/foods/{id}"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<FoodInput>> Update(string id, FoodInput input, CancellationToken ct) =>
        Run(() => library.Update(id, input, ct));

    [HttpPost("doctor/foods/import"), Authorize(Policy = "Doctor")]
    public Task<ActionResult<ImportResult>> Import(FoodImport input, CancellationToken ct) =>
        Run(() => library.Import(input, ct));
}
