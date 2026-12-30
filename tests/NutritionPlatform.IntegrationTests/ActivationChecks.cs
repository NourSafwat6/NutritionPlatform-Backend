using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class ActivationChecks
{
    private const string Path = "/api/auth/activate";
    private const string Validate = Path + "/validate";

    public static async Task<ActivationPreview> Preview(HttpClient client, Card card)
    {
        var response = await client.PostAsJsonAsync(Validate, new ValidateActivation(card.Code!));
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var model = (await response.Content.ReadFromJsonAsync<ActivationPreview>())!;
        Assert.Equal(card.Name, model.Name);
        Assert.Equal(card.Phone, model.Phone);
        Assert.Equal(card.Gender, model.Gender);
        return model;
    }

    private static async Task Error(HttpResponseMessage response, string error)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(error, await response.Content.ReadAsStringAsync());
    }

    public static async Task<AuthenticationHeaderValue> Run(HttpClient client, AppDbContext db, Card old, ActivationPreview revoked,
        Card current, Action<TimeSpan> advance)
    {
        var secretary = client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization = null;
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + "1";
        var input = new ActivatePatient(revoked.Ticket, "test.patient", secret);
        await Error(await client.PostAsJsonAsync(Path, input), "wrong");
        await Error(await client.PostAsJsonAsync(Validate, new ValidateActivation(old.Code!)), "wrong");

        advance(TimeSpan.FromDays(8));
        try { await Error(await client.PostAsJsonAsync(Validate, new ValidateActivation(current.Code!)), "expired"); }
        finally { advance(TimeSpan.Zero); }
        var preview = await Preview(client, current);
        input = input with { Ticket = preview.Ticket };
        await Error(await client.PostAsJsonAsync("https://beta.localhost" + Path, input), "wrong");
        await Error(await client.PostAsJsonAsync(Path, input with { Ticket = "invalid" }), "wrong");
        await Error(await client.PostAsJsonAsync(Path, input with { Username = "01012345678" }), "invalid_username");
        await Error(await client.PostAsJsonAsync(Path, input with { Password = secret[..4] }), "invalid_password");
        Assert.Equal(HttpStatusCode.Conflict,
            (await client.PostAsJsonAsync(Path, input with { Username = "OwNeR" })).StatusCode);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync(Path, input),
            client.PostAsJsonAsync(Path, input with { Username = "other.patient" }));
        var accepted = Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        await Error(Assert.Single(attempts, x => !x.IsSuccessStatusCode), "used");
        var grant = (await accepted.Content.ReadFromJsonAsync<AccessResponse>())!;
        Assert.Equal(current.Id, grant.PatientId);
        Assert.Equal("Patient", grant.Role);
        Assert.DoesNotContain("expires=", accepted.Headers.GetValues("Set-Cookie").Single().ToLowerInvariant());
        Assert.Equal(1, await db.Set<TenantMembership>().CountAsync(x =>
            x.NormalizedUsername == "OTHER.PATIENT" || x.NormalizedUsername == "TEST.PATIENT"));
        var linked = await db.Set<Patient>().AsNoTracking().SingleAsync(p => p.Id == current.Id);
        Assert.NotNull(linked.UserId);
        var session = await db.Set<UserSession>().SingleAsync(x => x.UserId == linked.UserId);
        Assert.Equal(TimeSpan.FromHours(8), session.ExpiresAt - session.IssuedAt);
        await Error(await client.PostAsJsonAsync(Path, input), "used");
        await Error(await client.PostAsJsonAsync(Validate, new ValidateActivation(current.Code!)), "used");
        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await client.PostAsJsonAsync(Validate, new ValidateActivation(current.Code!))).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", grant.AccessToken);
        await PatientChecks.Self(client, current.Id);
        await FoodChecks.ReadOnly(client);
        await TemplateChecks.Restricted(client, true);
        Assert.Equal(current.Id, (await client.GetFromJsonAsync<Profile>("/api/auth/me"))!.PatientId);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/secretary/dashboard")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(grant.Username, secret, "Patient"))).StatusCode);
        client.DefaultRequestHeaders.Authorization = secretary;
        return new AuthenticationHeaderValue("Bearer", grant.AccessToken);
    }
}
