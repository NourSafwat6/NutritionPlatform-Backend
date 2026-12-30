using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class ReceptionChecks
{
    internal static async Task Run(HttpClient client, AppDbContext db, Guid owner, string secret, Action<TimeSpan> advance)
    {
        const string intake = "/api/secretary/intakes";
        const string dashboard = "/api/secretary/dashboard";
        var ownerAuth = client.DefaultRequestHeaders.Authorization;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(dashboard)).StatusCode);
        var staff = new SecretaryRequest("desk", secret);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/secretaries",
            staff with { DefaultDoctorId = Guid.NewGuid() })).StatusCode);
        var created = await client.PostAsJsonAsync("/api/secretaries", staff);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.DoesNotContain(secret, await created.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/secretaries", staff)).StatusCode);
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("desk", secret, "Secretary"));
        var jwt = (await login.Content.ReadFromJsonAsync<AccessResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/secretaries", staff)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("https://beta.localhost" + intake)).StatusCode);
        var tenant = db.CurrentTenantId;
        var category = new FoodCategory { TenantId = tenant, Code = "protein", Name = "Demo" };
        db.Add(category);
        db.Add(new Food { TenantId = tenant, CategoryId = category.Id, CreatedByUserId = owner,
            CreatedAt = DateTimeOffset.UtcNow, Code = "chicken-breast", Name = "Demo", CaloriesPer100g = 165,
            ProteinPer100g = 31, FatPer100g = 3.6m, CarbsPer100g = 0 });
        db.Add(new PlanTemplate { TenantId = tenant, Code = "cut", Name = "Demo", CreatedById = owner,
            CreatedAt = DateTimeOffset.UtcNow, Status = "Published" });
        await db.SaveChangesAsync();
        await FoodChecks.ReadOnly(client);
        await TemplateChecks.Restricted(client, false);
        var before = (await client.GetFromJsonAsync<Counts>(dashboard))!;
        var body = new IntakeRequest("Desk Sample", "+20 10 12345678", "female", "إنقاص وزن",
            new(["diabetes"], ["chicken-breast"], "private", "private"), "35", "160", "70", "cut");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(intake,
            body with { TemplateId = "missing" })).StatusCode);
        var saved = await client.PostAsJsonAsync(intake, body);
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        Assert.True(saved.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain("private", await saved.Content.ReadAsStringAsync());
        var card = (await saved.Content.ReadFromJsonAsync<Card>())!;
        Assert.Matches("^[0-9]{6}$", card.Code!);
        Assert.Equal(card.CodeIssuedAt.AddDays(7), card.CodeExpiresAt);
        var patient = await db.Set<Patient>().SingleAsync(p => p.Id == card.Id);
        Assert.Equal(owner, patient.AssignedDoctorId);
        Assert.NotNull(patient.SelectedTemplateId);
        Assert.True(await db.Set<PatientFoodPreference>().AnyAsync(x => x.PatientId == patient.Id));
        Assert.True(await db.Set<PatientCondition>().AnyAsync(x => x.PatientId == patient.Id));
        var row = await db.Set<ActivationCode>().AsNoTracking().SingleAsync(c => c.PatientId == card.Id);
        Assert.NotEqual(card.Code, row.CodeHash);
        Assert.NotEqual(card.Code, row.ProtectedCode);
        Assert.Equal(card.Code, Assert.Single((await client.GetFromJsonAsync<Card[]>(intake + "?q=Desk"))!).Code);
        Assert.Equal(before.Pending + 1, (await client.GetFromJsonAsync<Counts>(dashboard))!.Pending);
        var replace = intake + "/" + card.Id + "/reissue-code";
        var priorPreview = await ActivationChecks.Preview(client, card);
        var changed = await client.PostAsync(replace, null);
        changed.EnsureSuccessStatusCode();
        var current = (await changed.Content.ReadFromJsonAsync<Card>())!;
        Assert.NotEqual(card.Code, current.Code);
        Assert.True(await db.Set<ActivationCode>().AnyAsync(x => x.Id == row.Id && x.RevokedAt != null && x.ProtectedCode == null));
        var patientAuth = await ActivationChecks.Run(client, db, card, priorPreview, current, advance);
        var used = Assert.Single((await client.GetFromJsonAsync<Card[]>(intake + "?q=01012345678"))!);
        Assert.Equal("activated", used.Status);
        Assert.Equal(current.Code, used.Code);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync(replace, null)).StatusCode);
        Assert.Equal(before.Activated + 1, (await client.GetFromJsonAsync<Counts>(dashboard))!.Activated);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/doctor/patients/" + card.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/doctor/patients/{card.Id}/plan")).StatusCode);
        client.DefaultRequestHeaders.Authorization = ownerAuth;
        await PatientChecks.Doctor(client, db, owner, body, card.Id);
        await PlanChecks.Run(client, db, card.Id, patientAuth);
    }
}
