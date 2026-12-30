using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Application.Foods;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class FoodChecks
{
    private const string Foods = "/api/foods";
    private const string Manage = "/api/doctor/foods";
    private static readonly FoodInput Sample = new("test-food", "صنف تجريبي", "protein", 100, 15, 4, 3);

    internal static async Task ReadOnly(HttpClient client)
    {
        Assert.NotEmpty((await client.GetFromJsonAsync<CategoryItem[]>(Foods + "/categories"))!);
        Assert.NotEmpty((await client.GetFromJsonAsync<FoodInput[]>(Foods))!);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Manage, Sample)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Manage + "/import",
            new FoodImport([], [Sample]))).StatusCode);
    }

    internal static async Task Owner(HttpClient client, AppDbContext db, IPasswords hash, string pass)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("https://beta.localhost" + Foods)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Foods + "/absent")).StatusCode);
        var invalid = new FoodImport([new("fruit", "فاكهة")],
            [Sample, Sample with { Id = "other", Category = "unknown" }]);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Manage + "/import", invalid)).StatusCode);
        Assert.DoesNotContain((await client.GetFromJsonAsync<CategoryItem[]>(Foods + "/categories"))!, c => c.Id == "fruit");
        var created = await client.PostAsJsonAsync(Manage, Sample);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var item = (await created.Content.ReadFromJsonAsync<FoodInput>())!;
        Assert.NotNull(item.Version);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Manage, Sample)).StatusCode);
        Assert.Equal("test-food", Assert.Single((await client.GetFromJsonAsync<FoodInput[]>(
            Foods + "?category=protein&q=" + Uri.EscapeDataString("تجريبي")))!).Id);
        var updated = item with { Kcal = 200 };
        (await client.PutAsJsonAsync(Manage + "/" + item.Id, updated)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(Manage + "/" + item.Id, item)).StatusCode);
        Assert.Equal(200m, (await client.GetFromJsonAsync<FoodInput>(Foods + "/" + item.Id))!.Kcal);
        var portion = await client.PostAsJsonAsync(Foods + "/calculate", new { item.Id, grams = 50, kcal = 999 });
        Assert.Equal(100m, (await portion.Content.ReadFromJsonAsync<Portion>())!.Exact.Kcal);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Foods + "/calculate",
            new PortionRequest(item.Id, 0))).StatusCode);

        var fruit = Sample with { Id = "test-fruit", Category = "fruit" };
        var batch = new FoodImport([new("fruit", "فاكهة")], [fruit]);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(Manage + "/import",
            batch with { Foods = [fruit, fruit] })).StatusCode);
        var result = await client.PostAsJsonAsync(Manage + "/import", batch);
        result.EnsureSuccessStatusCode();
        Assert.Equal(new ImportResult(1, 1), await result.Content.ReadFromJsonAsync<ImportResult>());
        Assert.Single((await client.GetFromJsonAsync<FoodInput[]>(Foods + "?category=fruit"))!);

        var online = await db.Set<Patient>().SingleAsync(x => x.FullName == "Online Sample");
        var query = Foods + "?forPatientId=" + online.Id;
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(query)).StatusCode);
        online.AllergyDetails = null;
        await db.SaveChangesAsync();
        var allowed = (await client.GetFromJsonAsync<FoodInput[]>(query))!;
        Assert.Equal("chicken-breast", Assert.Single(allowed).Id);
        var condition = await db.Set<HealthCondition>().SingleAsync(c => c.Code == "allergy");
        db.Add(new PatientCondition { TenantId = db.CurrentTenantId, PatientId = online.Id, ConditionId = condition.Id });
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await client.GetAsync(query)).StatusCode);

        await TemplateChecks.Owner(client);
        var staff = await db.Set<TenantMembership>().Where(m => m.NormalizedUsername == "STAFF")
            .Select(m => m.UserId).SingleAsync();
        var account = await db.Set<User>().SingleAsync(u => u.Id == staff);
        account.PasswordHash = hash.Hash(account, pass);
        await db.SaveChangesAsync();
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("staff", pass, "Doctor"));
        login.EnsureSuccessStatusCode();
        var grant = (await login.Content.ReadFromJsonAsync<AccessResponse>())!;
        var saved = client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", grant.AccessToken);
        await ReadOnly(client);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(query)).StatusCode);
        client.DefaultRequestHeaders.Authorization = saved;
    }
}
