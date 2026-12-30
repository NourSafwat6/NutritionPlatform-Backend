using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Patients;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class PatientChecks
{
    private const string Patients = "/api/doctor/patients";
    private const string Inbox = "/api/doctor/registrations";

    internal static async Task Self(HttpClient client, Guid patientId)
    {
        const string url = "/api/patients/me";
        const string settings = url + "/settings";
        var profile = (await client.GetFromJsonAsync<PatientProfile>(url + "?patientId=" + Guid.NewGuid()))!;
        Assert.Equal(patientId, profile.Row.Id);
        Assert.Equal("cut", profile.TemplateId);
        Assert.Contains("diabetes", profile.Health.Conditions);
        Assert.Contains("chicken-breast", profile.Health.LikedFoodIds);
        Assert.Equal(120, profile.TotalDays);
        Assert.Equal(12, profile.DaysPerBlock);
        Assert.Null(profile.Row.Day);
        Assert.True(profile.Row.Activated);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Patients)).StatusCode);
        Assert.Equal(Preferences.Defaults, await client.GetFromJsonAsync<Preferences>(settings));
        var value = new Preferences("en", false, false, true, false, true);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(settings, new { language = "en" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(settings, value with { Language = "xx" })).StatusCode);
        (await client.PutAsJsonAsync(settings, value)).EnsureSuccessStatusCode();
        Assert.Equal(value, await client.GetFromJsonAsync<Preferences>(settings));
        (await client.PutAsJsonAsync(settings, Preferences.Defaults)).EnsureSuccessStatusCode();
        Assert.Equal(Preferences.Defaults, await client.GetFromJsonAsync<Preferences>(settings));
    }

    internal static async Task Doctor(HttpClient client, AppDbContext db, Guid doctor, IntakeRequest body, Guid fromDesk)
    {
        var other = await db.Set<TenantMembership>().Where(x => x.NormalizedUsername == "STAFF")
            .Select(x => x.UserId).SingleAsync();
        var tenant = db.CurrentTenantId;
        RegistrationRequest Request(Guid? assigned) => new()
        {
            TenantId = tenant, AssignedDoctorId = assigned, FullName = "Online Sample", PhoneNumber = "01012345678",
            Goal = body.Goal, Source = "تسجيل ذاتي", Status = "pending", Age = 35, CreatedAt = DateTimeOffset.UtcNow
        };
        var accepted = Request(doctor);
        var rejected = Request(doctor);
        var hidden = Request(other);
        var foreign = body.PatientFor(tenant, other, other, DateTimeOffset.UtcNow);
        foreign.TrackingStatus = "late";
        var committed = body.PatientFor(tenant, doctor, doctor, DateTimeOffset.UtcNow);
        committed.TrackingStatus = "on-track";
        var late = body.PatientFor(tenant, doctor, doctor, DateTimeOffset.UtcNow);
        late.TrackingStatus = "late";
        db.AddRange(accepted, rejected, hidden, Request(null), foreign, committed, late);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/patients/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("https://beta.localhost" + Patients)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Patients + "/" + foreign.Id)).StatusCode);
        var visible = (await client.GetFromJsonAsync<PatientProfile>(Patients + "/" + fromDesk))!;
        Assert.Equal(fromDesk, visible.Row.Id);
        Assert.True(visible.Row.Activated);
        Assert.Equal(70m, visible.Weight);
        Assert.Equal("private", visible.Health.Notes);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(Patients + "?filter=bad")).StatusCode);
        var list = (await client.GetFromJsonAsync<PatientPage>(Patients + "?q=Desk"))!;
        Assert.Equal(3, list.Matching);
        Assert.DoesNotContain(list.Items, x => x.Id == foreign.Id);
        Assert.Equal(late.Id, Assert.Single((await client.GetFromJsonAsync<PatientPage>(Patients + "?filter=late"))!.Items).Id);
        Assert.Equal(committed.Id, Assert.Single((await client.GetFromJsonAsync<PatientPage>(Patients + "?filter=on-track"))!.Items).Id);
        Assert.Empty((await client.GetFromJsonAsync<PatientPage>(Patients + "?q=01012345678"))!.Items);
        var pending = (await client.GetFromJsonAsync<Registration[]>(Inbox))!;
        Assert.Equal(2, pending.Length);
        Task<HttpResponseMessage> Decide(Guid id, bool accept) =>
            client.PostAsJsonAsync($"{Inbox}/{id}/decision", new { accept });
        Assert.Equal(HttpStatusCode.NotFound, (await Decide(hidden.Id, true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync($"{Inbox}/{accepted.Id}/decision", new { })).StatusCode);
        var decisions = await Task.WhenAll(Decide(accepted.Id, true), Decide(accepted.Id, true));
        Assert.Single(decisions, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(decisions, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.Conflict, (await Decide(accepted.Id, false)).StatusCode);
        (await Decide(rejected.Id, false)).EnsureSuccessStatusCode();
        Assert.Empty((await client.GetFromJsonAsync<Registration[]>(Inbox))!);
        Assert.Null(Assert.Single((await client.GetFromJsonAsync<Registration[]>(Inbox + "?status=accepted"))!).PatientId);
        var online = body with { Name = "Online Sample" };
        var link = Patients + "?registrationId=";
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync(link + rejected.Id, online)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(link + hidden.Id, online)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(link + accepted.Id,
            online with { TemplateId = "missing" })).StatusCode);
        var complete = await Task.WhenAll(client.PostAsJsonAsync(link + accepted.Id, online),
            client.PostAsJsonAsync(link + accepted.Id, online));
        Assert.Equal(new[] { 201, 409 }, complete.Select(x => (int)x.StatusCode).Order().ToArray());
        var success = Assert.Single(complete, x => x.StatusCode == HttpStatusCode.Created);
        Assert.Single(complete, x => x.StatusCode == HttpStatusCode.Conflict);
        var saved = (await success.Content.ReadFromJsonAsync<NewPatient>())!;
        Assert.Matches("^[0-9]{6}$", saved.ActivationCode);
        var patient = await db.Set<Patient>().SingleAsync(p => p.FullName == "Online Sample");
        Assert.Equal(doctor, patient.AssignedDoctorId);
        Assert.Null(patient.UserId);
        Assert.Equal(patient.Id, saved.Id);
        Assert.Equal(patient.Id, Assert.Single((await client.GetFromJsonAsync<Registration[]>(Inbox + "?status=accepted"))!).PatientId);
        var direct = await client.PostAsJsonAsync(Patients, body with { Name = "Direct Sample" });
        Assert.Equal(HttpStatusCode.Created, direct.StatusCode);
        var newest = Assert.Single((await client.GetFromJsonAsync<PatientPage>(Patients + "?pageSize=1&filter=watch"))!.Items);
        Assert.Equal("Direct Sample", newest.Name);
        Assert.False(newest.Activated);
        Assert.Null(newest.Block);
        Assert.Empty((await client.GetFromJsonAsync<Registration[]>(Inbox))!);
    }
}
