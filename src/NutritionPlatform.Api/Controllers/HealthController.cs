using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.Api.Controllers;

[ApiController]
[Microsoft.AspNetCore.Authorization.AllowAnonymous]
[Route("health")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Live() => Ok(new { status = "Healthy" });

    [HttpGet("ready")]
    public async Task<IActionResult> Ready([FromServices] AppDbContext db, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(db.Database.GetConnectionString()) ||
            !await db.Database.CanConnectAsync(token))
            return StatusCode(503, new { error = "database_unavailable" });

        return Ok(new { status = "Healthy" });
    }
}
