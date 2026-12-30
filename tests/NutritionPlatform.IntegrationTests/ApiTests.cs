using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

public class ApiTests
{
    private static WebApplicationFactory<Program> Host(string environment = "Development",
        string connection = "") => new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            b.UseSetting("Jwt:SigningKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64)));
            b.UseSetting("ConnectionStrings:Nutrition", connection);
            b.UseSetting("Cors:Origins:0", "http://localhost:3000");
        });

    private static HttpClient Client(WebApplicationFactory<Program> host) =>
        host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    [Fact]
    public async Task LiveWithoutDatabaseButNotReady()
    {
        using var host = Host();
        using var client = Client(host);
        var live = await client.GetFromJsonAsync<JsonElement>("/health");
        Assert.Equal("Healthy", live.GetProperty("status").GetString());
        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        Assert.Equal("{\"error\":\"database_unavailable\"}", await ready.Content.ReadAsStringAsync());
    }

    [Fact]
    public void SqlProviderConfiguredWithoutDefaultTenant()
    {
        using var host = Host();
        using var scope = host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(db.Database.IsSqlServer());
        Assert.Throws<InvalidOperationException>(() => db.CurrentTenantId);
    }

    [Fact]
    public async Task DevelopmentDocumentationIncludesHealth()
    {
        using var host = Host();
        using var client = Client(host);
        var spec = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        Assert.True(spec.GetProperty("paths").TryGetProperty("/health", out _));
        Assert.Contains("Swagger UI", await client.GetStringAsync("/swagger/index.html"));
    }

    [Theory]
    [InlineData("/swagger/index.html")]
    [InlineData("/openapi/v1.json")]
    public async Task ProductionDoesNotExposeDocs(string path)
    {
        using var host = Host("Production");
        using var client = Client(host);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path)).StatusCode);
    }

    [Theory]
    [InlineData("https://other.example", false)]
    [InlineData("http://localhost:3000", true)]
    public async Task OnlyConfiguredOriginAllowed(string origin, bool allowed)
    {
        using var host = Host();
        using var client = Client(host);
        client.DefaultRequestHeaders.Add("Origin", origin);
        var response = await client.GetAsync("/health");
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [SqlFact]
    public async Task ReadinessConnectsToConfiguredSqlServer()
    {
        using var host = Host(connection: Environment.GetEnvironmentVariable("NUTRITION_TEST_SQL")!);
        using var client = Client(host);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    public sealed class SqlFactAttribute : FactAttribute
    {
        public SqlFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NUTRITION_TEST_SQL")))
                Skip = "Set NUTRITION_TEST_SQL to enable the read-only SQL connectivity test.";
        }
    }
}
