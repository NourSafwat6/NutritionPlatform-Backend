using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure;
using NutritionPlatform.Infrastructure.Persistence;
using NutritionPlatform.Infrastructure.Tenancy;

namespace NutritionPlatform.IntegrationTests;

public class TenantSqlTests
{
    private static Tenant Clinic(string slug) => new()
    {
        Slug = slug, ClinicName = slug, DisplayName = "Demo", TimeZoneId = "Africa/Cairo",
        DefaultLanguage = "ar", Phone = "private", PrimaryColor = "#123456"
    };

    [IsolationFact]
    public async Task ClinicsAreIsolatedOnSqlServer()
    {
        // Use only a newly created disposable database on this machine.
        var name = "NutritionIsolation_" + Guid.NewGuid().ToString("N");
        var settings = new SqlConnectionStringBuilder
        {
            DataSource = "localhost", IntegratedSecurity = true, TrustServerCertificate = true,
            InitialCatalog = "master", Pooling = false, ConnectTimeout = 90, CommandTimeout = 90
        };
        await using var admin = new SqlConnection(settings.ConnectionString);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{name}]";
        await command.ExecuteNonQueryAsync();
        try
        {
            settings.InitialCatalog = name;
            await VerifyIsolation(settings.ConnectionString);
        }
        finally
        {
            command.CommandText = $"DROP DATABASE [{name}]";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task VerifyIsolation(string connection)
    {
        await using var services = new ServiceCollection().AddInfrastructure(connection).BuildServiceProvider(true);
        await using var anon = services.CreateAsyncScope();
        var unbound = anon.ServiceProvider.GetRequiredService<AppDbContext>();
        await unbound.Database.MigrateAsync();
        Assert.Empty(await unbound.Database.GetPendingMigrationsAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => unbound.Set<Tenant>().ToListAsync());

        var first = Clinic("alpha");
        var second = Clinic("beta");
        Guid alice = Guid.NewGuid(), bob = Guid.NewGuid();
        var a = await TenantProvisioning.CreateAsync(connection, first, alice, "owner");
        var b = await TenantProvisioning.CreateAsync(connection, second, bob, "owner");
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            TenantProvisioning.CreateAsync(connection, Clinic("alpha"), Guid.NewGuid(), "other"));

        var directory = anon.ServiceProvider.GetRequiredService<ITenantDirectory>();
        Assert.Null(await directory.ResolveAsync("beta", a, alice, default));
        Assert.Null(await directory.ResolveAsync("alpha", a, bob, default));
        await using var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<TenantContext>();
        Assert.True(await context.BindAsync(directory, "alpha", a, alice, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.BindAsync(directory, "beta", b, bob, default));
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await SchemaChecks.VerifyAsync(db, a, alice, bob);
        var members = db.Set<TenantMembership>();
        Assert.Equal(a, (await db.Set<Tenant>().SingleAsync()).TenantId);
        Assert.False(await members.AnyAsync(m => m.UserId == bob));
        Assert.Null(await members.FindAsync(b, bob));
        Assert.Empty(await db.Set<Tenant>().Where(t => t.Slug.Contains("beta")).ToListAsync());
        var staff = new TenantMembership(a, Guid.NewGuid(), "staff", MemberRole.Doctor);
        members.Add(staff);
        await db.SaveChangesAsync();
        members.Add(new TenantMembership(a, Guid.NewGuid(), " STAFF ", MemberRole.Secretary));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();

        foreach (var state in new[] { EntityState.Added, EntityState.Modified, EntityState.Deleted })
        {
            var foreign = new TenantMembership(b, bob, "owner", MemberRole.Doctor);
            db.Entry(foreign).State = state;
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => db.SaveChangesAsync());
            Assert.Throws<UnauthorizedAccessException>(() => db.SaveChanges());
            db.ChangeTracker.Clear();
        }
        members.Add(new TenantMembership(a, Guid.NewGuid(), "admin", MemberRole.Doctor, true));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<InvalidOperationException>(() => members.IgnoreQueryFilters().ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            members.FromSqlRaw("SELECT * FROM TenantMemberships").ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.Database.ExecuteSqlRawAsync("SELECT 1"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            db.Database.SqlQueryRaw<int>("SELECT 1 AS [Value]").ToListAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            members.ExecuteUpdateAsync(setters => setters.SetProperty(m => m.NormalizedUsername, "BULK")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => members.ExecuteDeleteAsync());
        Assert.NotNull(await directory.ResolveAsync("beta", b, bob, default));

        async Task Export(string slug, Guid id, Guid user)
        {
            await using var request = services.CreateAsyncScope();
            var provider = request.ServiceProvider;
            var tenant = provider.GetRequiredService<TenantContext>();
            Assert.True(await tenant.BindAsync(provider.GetRequiredService<ITenantDirectory>(), slug, id, user, default));
            var rows = await provider.GetRequiredService<AppDbContext>().Set<TenantMembership>()
                .AsNoTracking().Select(m => new { m.TenantId, m.UserId }).ToArrayAsync();
            Assert.NotEmpty(rows);
            Assert.All(rows, row => Assert.Equal(id, row.TenantId));
        }
        await Task.WhenAll(Export("alpha", a, alice), Export("beta", b, bob));
        await AccountChecks.RunAsync(connection, db, alice);

        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("Jwt:SigningKey", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(64)))
                .UseSetting("ConnectionStrings:Nutrition", connection));
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://alpha.localhost") });
        client.DefaultRequestHeaders.Add("X-Tenant-Id", b.ToString());
        var body = await client.GetStringAsync("/api/tenant/branding");
        using var json = JsonDocument.Parse(body);
        Assert.Equal("alpha", json.RootElement.GetProperty("clinicName").GetString());
        Assert.False(json.RootElement.TryGetProperty("tenantId", out _));
        Assert.DoesNotContain("private", body);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync("https://unknown.localhost/api/tenant/branding")).StatusCode);
    }

    public sealed class IsolationFactAttribute : FactAttribute
    {
        public IsolationFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("NUTRITION_TEST_ISOLATION") != "1")
                Skip = "Opt in to a disposable localhost SQL database with NUTRITION_TEST_ISOLATION=1.";
        }
    }
}
