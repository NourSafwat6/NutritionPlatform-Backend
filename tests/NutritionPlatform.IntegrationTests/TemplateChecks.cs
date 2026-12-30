using System.Net;
using System.Net.Http.Json;
using NutritionPlatform.Application.Templates;

namespace NutritionPlatform.IntegrationTests;

internal static class TemplateChecks
{
    private const string Path = "/api/doctor/plan-templates";
    private static TemplateInput Sample(string food) => new("قالب اختبار", 120, null, "تجربة",
        [new("وجبة", "08:00", 120, null, [new("صنف", "100 جم", [new(food, 100)])])]);

    internal static async Task Restricted(HttpClient client, bool patient)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(Path, Sample("test-food"))).StatusCode);
        if (patient) Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Path)).StatusCode);
        else
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Path + "/cut")).StatusCode);
            var cards = await client.GetFromJsonAsync<TemplateCard[]>(Path);
            Assert.All(cards!, c => Assert.True(c.Active && c.Version == null && c.Patients == null));
        }
    }

    internal static async Task Owner(HttpClient client)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("https://beta.localhost" + Path)).StatusCode);
        var created = await client.PostAsJsonAsync(Path, Sample("test-food"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var draft = (await created.Content.ReadFromJsonAsync<TemplateCard>())!;
        Assert.False(draft.Active);
        async Task<HttpResponseMessage> Send(TemplateCard card, string suffix, HttpMethod method, TemplateInput? body = null)
        {
            using var request = new HttpRequestMessage(method, Path + "/" + card.Id + suffix);
            request.Headers.Add("X-Version", card.Version);
            if (body != null) request.Content = JsonContent.Create(body);
            return await client.SendAsync(request);
        }
        async Task<TemplateCard> Change(TemplateCard card, string suffix)
        {
            var response = await Send(card, suffix, HttpMethod.Post);
            response.EnsureSuccessStatusCode();
            return (await response.Content.ReadFromJsonAsync<TemplateCard>())!;
        }
        var published = await Change(draft, "/publish");
        Assert.True(published.Active);
        Assert.Equal(HttpStatusCode.Conflict, (await Send(draft, "/unpublish", HttpMethod.Post)).StatusCode);
        Assert.Equal(published.Id, (await client.GetFromJsonAsync<TemplateCard>(Path + "/suggested?goal=تجربة"))!.Id);
        var copy = await Change(published, "/clone");
        Assert.False(copy.Active);
        Assert.NotEqual(copy.Id, published.Id);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await Send(copy, "", HttpMethod.Put, Sample("absent"))).StatusCode);
        var preview = (await client.GetFromJsonAsync<TemplatePreview>(Path + "/" + copy.Id))!;
        Assert.Equal("test-food", preview.Slots[0].Options[0].Ingredients[0].FoodId);
        var edit = await Send(copy, "", HttpMethod.Put, Sample("chicken-breast"));
        edit.EnsureSuccessStatusCode();
        var original = (await client.GetFromJsonAsync<TemplatePreview>(Path + "/" + published.Id))!;
        Assert.Equal("test-food", original.Slots[0].Options[0].Ingredients[0].FoodId);
        var changed = (await edit.Content.ReadFromJsonAsync<TemplateCard>())!;
        (await Send(changed, "", HttpMethod.Delete)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path + "/" + copy.Id)).StatusCode);
        Assert.False((await Change(published, "/unpublish")).Active);
    }
}
