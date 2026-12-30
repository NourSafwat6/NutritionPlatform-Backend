using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using NutritionPlatform.Api.Tenancy;
using NutritionPlatform.Application.Abstractions;

namespace NutritionPlatform.Api.Controllers;

[ApiController]
[Route("api/tenant")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class TenantController(ITenantDirectory directory, IConfiguration config) : ControllerBase
{
    [HttpGet("branding")]
    [AllowAnonymous]
    [ProducesResponseType<PublicBranding>(200)]
    [ProducesResponseType(404)]
    [ProducesResponseType(503)]
    public async Task<IActionResult> Branding(CancellationToken token)
    {
        var slug = TenantHost.Slug(Request.Host, config);
        if (slug == null) return NotFound(new { error = "tenant_not_found" });
        if (string.IsNullOrWhiteSpace(config.GetConnectionString("Nutrition")))
            return StatusCode(503, new { error = "tenant_directory_unavailable" });
        try
        {
            var branding = await directory.BrandingAsync(slug, token);
            return branding == null ? NotFound(new { error = "tenant_not_found" }) : Ok(branding);
        }
        catch (SqlException)
        {
            return StatusCode(503, new { error = "tenant_directory_unavailable" });
        }
    }
}
