using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Api.Tenancy;

public static class TenantHost
{
    public static string? Slug(HostString host, IConfiguration configuration)
    {
        var domain = configuration["Tenancy:BaseDomain"];
        if (string.IsNullOrWhiteSpace(domain)) return null;
        var name = host.Host.ToLowerInvariant();
        if (domain == "localhost" && name.EndsWith(".dev.localhost", StringComparison.Ordinal))
            domain = "dev.localhost";
        var suffix = "." + domain;
        if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return null;
        var slug = name[..^suffix.Length];
        return Tenant.ValidSlug(slug) ? slug : null;
    }
}

public sealed class TenantMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext http, TenantContext scope, ITenantDirectory directory,
        IConfiguration configuration)
    {
        var endpoint = http.GetEndpoint();
        if (endpoint == null || endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() != null)
        {
            await next(http);
            return;
        }

        var identity = http.User.Identity as System.Security.Claims.ClaimsIdentity;
        if (identity?.IsAuthenticated != true)
        {
            http.Response.StatusCode = 401;
            return;
        }

        var slug = TenantHost.Slug(http.Request.Host, configuration);
        if (slug == null || !Guid.TryParse(identity.FindFirst("tenant_id")?.Value, out var tenantId)
            || !Guid.TryParse(identity.FindFirst("sub")?.Value, out var userId)
            || !await scope.BindAsync(directory, slug, tenantId, userId, http.RequestAborted))
        {
            http.Response.StatusCode = 403;
            return;
        }
        await next(http);
    }
}
