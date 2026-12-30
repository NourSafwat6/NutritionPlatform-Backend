using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using NutritionPlatform.Api.Tenancy;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Domain.Tenants;
using System.Security.Claims;

namespace NutritionPlatform.IntegrationTests;

public class TenantHttpTests
{
    private sealed class DirectoryStub(TenantMembership owner) : ITenantDirectory
    {
        public Task<PublicBranding?> BrandingAsync(string slug, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<TenantMembership?> ResolveAsync(string slug, Guid tenantId, Guid userId,
            CancellationToken token) => Task.FromResult(slug == "alpha" && tenantId == owner.TenantId
                && owner.UserId == userId ? owner : null);
    }

    [Theory]
    [InlineData("alpha.localhost", false, 401)]
    [InlineData("beta.localhost", true, 403)]
    [InlineData("alpha.localhost", true, 200)]
    public async Task ProtectedRouteRequiresMatchingIdentity(string host, bool signedIn, int expected)
    {
        var owner = new TenantMembership(Guid.NewGuid(), Guid.NewGuid(), "demo", MemberRole.Doctor, true);
        var http = new DefaultHttpContext();
        http.SetEndpoint(new Endpoint(_ => Task.CompletedTask, new EndpointMetadataCollection(), "test"));
        http.Request.Host = new HostString(host);
        http.Request.Headers["X-Tenant-Id"] = Guid.NewGuid().ToString();
        if (signedIn)
            http.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim("sub", owner.UserId.ToString()),
                new Claim("tenant_id", owner.TenantId.ToString())
            }, "test-only"));
        var scope = new TenantContext();
        var pipeline = new TenantMiddleware(_ =>
        {
            Assert.Same(owner, scope.Member);
            return Task.CompletedTask;
        });
        await pipeline.InvokeAsync(http, scope, new DirectoryStub(owner),
            new ConfigurationManager { ["Tenancy:BaseDomain"] = "localhost" });
        Assert.Equal(expected, http.Response.StatusCode);
        if (expected != 200) Assert.Null(scope.Member);
    }

    [Theory]
    [InlineData("clinic-a.example.org:7194", "clinic-a")]
    [InlineData("CLINIC-A.example.org", "clinic-a")]
    [InlineData("example.org", null)]
    [InlineData("a.b.example.org", null)]
    [InlineData("a.example.org.invalid", null)]
    [InlineData("invalidexample.org", null)]
    public void HostRequiresExactParentDomain(string name, string? expected)
    {
        var config = new ConfigurationManager { ["Tenancy:BaseDomain"] = "example.org" };
        Assert.Equal(expected, TenantHost.Slug(new HostString(name), config));
    }

    [Theory]
    [InlineData("localhost", HttpStatusCode.NotFound)]
    [InlineData("clinic-a.localhost", HttpStatusCode.ServiceUnavailable)]
    public async Task NoFallbackOrSpoofedHeaders(string hostName, HttpStatusCode status)
    {
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("Jwt:SigningKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64)))
                .UseSetting("ConnectionStrings:Nutrition", ""));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://" + hostName) });
        client.DefaultRequestHeaders.Add("X-Tenant-Id", Guid.NewGuid().ToString());
        client.DefaultRequestHeaders.Add("X-Forwarded-Host", "another.localhost");
        var response = await client.GetAsync("/api/tenant/branding");
        Assert.Equal(status, response.StatusCode);
    }
}
