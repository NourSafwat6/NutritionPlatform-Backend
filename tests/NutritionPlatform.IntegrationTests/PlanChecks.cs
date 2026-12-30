using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Plans;
using NutritionPlatform.Domain.Plans;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class PlanChecks
{
    private const string Me = "/api/patients/me/plan";
    internal static async Task Run(HttpClient client, AppDbContext db, Guid id, AuthenticationHeaderValue patient)
    {
        string url = $"/api/doctor/patients/{id}/plan";
        var doctor = client.DefaultRequestHeaders.Authorization;
        client.DefaultRequestHeaders.Authorization = patient;
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Me)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        client.DefaultRequestHeaders.Authorization = doctor;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("https://beta.localhost" + url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/doctor/patients/{Guid.NewGuid()}/plan")).StatusCode);
        var initial = (await client.GetFromJsonAsync<PlanEditor>(url))!;
        Assert.Null(initial.Program);
        Assert.Empty(initial.Slots);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, new PlanSave([]))).StatusCode);
        async Task<HttpResponseMessage> Upload(byte[] bytes)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(bytes), "file", "picture.png");
            return await client.PostAsync(url + "/images", form);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await Upload([1, 2, 3])).StatusCode);
        var bytes = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        var photo = (await (await Upload(bytes)).Content.ReadFromJsonAsync<PlanImage>())!.Image;
        var key = Guid.ParseExact(photo.Split('/')[^1], "N");
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NutritionPlatform", "PlanImages", db.CurrentTenantId.ToString("N"), id.ToString("N"), key.ToString("N"));
        try
        {
            PlanSlot Slot(decimal kcal, string code) => new("وجبة", "8 ص", kcal,
                [new("صنف", "100 جم", Ingredients: [new(code, 100)])], Image: photo);
            var invalid = new PlanSave([Slot(250, "missing")]);
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync(url, invalid)).StatusCode);
            Assert.False(await db.Set<NutritionPlan>().AnyAsync(x => x.PatientId == id));
            var input = new PlanSave([Slot(250, "chicken-breast"), new("سناك", "12 م", 50, [new("خيار", "كمية")])]);
            var saved = await client.PutAsJsonAsync(url, input);
            saved.EnsureSuccessStatusCode();
            var editor = (await saved.Content.ReadFromJsonAsync<PlanEditor>())!;
            Assert.Equal(300m, editor.Targets.Kcal);
            Assert.Null(editor.Targets.Water);
            Assert.Equal(1, editor.Program!.Day);
            Assert.Equal(120, editor.Program.TotalDays);
            Assert.Equal(10, editor.Program.Blocks);
            var ownBlocks = db.Set<PlanBlock>().Where(b => b.PatientId == id);
            Assert.Equal(10, await ownBlocks.CountAsync());
            Assert.Equal(1, await ownBlocks.CountAsync(b => b.UnlockedAt != null));
            var numbers = await db.Set<PlanDay>().Where(d => ownBlocks.Any(b => b.Id == d.BlockId))
                .OrderBy(d => d.DayNumber).Select(d => d.DayNumber).ToArrayAsync();
            Assert.Equal(Enumerable.Range(1, 120), numbers);
            Assert.Equal(editor.Version, (await client.GetFromJsonAsync<PlanEditor>(url))!.Version);
            Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, input)).StatusCode);
            Assert.True((await client.GetFromJsonAsync<BlockView>(url + "/blocks/2"))!.Locked);
            client.DefaultRequestHeaders.Authorization = patient;
            Assert.Equal(bytes, await client.GetByteArrayAsync(photo));
            Assert.Equal(12, (await client.GetFromJsonAsync<BlockView>(Me + "/blocks/1"))!.Days.Length);
            Assert.Equal(12, (await client.GetFromJsonAsync<DayView>(Me + "/days/12"))!.Day);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Me + "/days/13")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Me + "/blocks/2")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(url, input)).StatusCode);
            client.DefaultRequestHeaders.Authorization = doctor;

            // Move the disposable fixture back one day without expiring authentication.
            var block = await db.Set<PlanBlock>().SingleAsync(b => b.PatientId == id && b.BlockNumber == 1);
            var plan = await db.Set<NutritionPlan>().SingleAsync(x => x.Id == block.NutritionPlanId);
            block.StartDate = plan.StartDate = block.StartDate!.Value.AddDays(-1);
            block.EndDate = block.EndDate!.Value.AddDays(-1);
            foreach (var d in await db.Set<PlanDay>().Where(d => d.BlockId == block.Id).ToListAsync())
                d.ScheduledDate = d.ScheduledDate!.Value.AddDays(-1);
            await db.SaveChangesAsync();
            var refreshed = (await client.GetFromJsonAsync<PlanEditor>(url))!;
            Assert.Equal(2, refreshed.Program!.Day);
            Assert.NotEqual(editor.Version, refreshed.Version);
            var change = new PlanSave([Slot(400, "chicken-breast")], refreshed.Version);
            (await client.PutAsJsonAsync(url, change)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Conflict, (await client.PutAsJsonAsync(url, change)).StatusCode);
            var history = (await client.GetFromJsonAsync<RevisionView[]>(url + "/history"))!;
            Assert.Equal(2, history.Length);
            Assert.Equal(2, history[0].Snapshot.FromDay);
            Assert.Single(history[1].Snapshot.Foods);
            client.DefaultRequestHeaders.Authorization = patient;
            Assert.Equal(250m, (await client.GetFromJsonAsync<DayView>(Me + "/days/1"))!.Slots[0].Kcal);
            Assert.Equal(400m, (await client.GetFromJsonAsync<DayView>(Me + "/today"))!.Slots[0].Kcal);
            Assert.Equal(400m, (await client.GetFromJsonAsync<DayView>(Me + "/days/12"))!.Slots[0].Kcal);
        }
        finally
        {
            client.DefaultRequestHeaders.Authorization = doctor;
            File.Delete(path);
        }
    }
}
