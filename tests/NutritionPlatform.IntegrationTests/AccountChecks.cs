using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class AccountChecks
{
    private sealed class Sink : IRecoveryDelivery
    {
        public bool Enabled => true;
        public string? Last { get; private set; }
        public Task DeliverAsync(Guid tenantId, Guid userId, string token, DateTimeOffset expiresAt)
        {
            Last = token;
            return Task.CompletedTask;
        }
    }

    private sealed class TestTime : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Offset;
    }

    internal static async Task RunAsync(string connection, AppDbContext db, Guid owner)
    {
        var sink = new Sink();
        var clock = new TestTime();
        using var api = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Nutrition", connection);
            b.UseSetting("Activation:LookupKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
            b.UseSetting("Jwt:SigningKey", Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
            b.ConfigureServices(services =>
            {
                services.AddSingleton<IRecoveryDelivery>(sink);
                services.AddSingleton<TimeProvider>(clock);
            });
        });
        using var client = api.CreateClient(new() { BaseAddress = new Uri("https://alpha.localhost"), HandleCookies = false });
        var hash = api.Services.GetRequiredService<IPasswords>();
        var account = await db.Set<User>().SingleAsync(u => u.Id == owner);
        string NewSecret() => "Z1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var pass = NewSecret();
        account.PasswordHash = hash.Hash(account, pass);
        await db.SaveChangesAsync();
        const string path = "/api/auth/";
        Task<HttpResponseMessage> Login(string password, string role = "Doctor") =>
            client.PostAsJsonAsync(path + "login", new LoginRequest("owner", password, role, true));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(pass, "Patient")).StatusCode);
        var login = await Login(pass);
        login.EnsureSuccessStatusCode();
        var cookie = login.Headers.GetValues("Set-Cookie").Single();
        Assert.Contains("httponly", cookie.ToLowerInvariant());
        Assert.Contains("secure", cookie.ToLowerInvariant());
        var access = (await login.Content.ReadFromJsonAsync<AccessResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access.AccessToken);
        await ReceptionChecks.Run(client, db, owner, NewSecret(), offset => clock.Offset = offset);
        await FoodChecks.Owner(client, db, hash, NewSecret());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(path + "me")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("https://beta.localhost/api/auth/me")).StatusCode);
        client.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        client.DefaultRequestHeaders.Add("Origin", "https://other.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(path + "refresh", null)).StatusCode);
        client.DefaultRequestHeaders.Remove("Origin");
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync(path + "refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(path + "refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path + "me")).StatusCode);
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Authorization = null;
        async Task<string> RequestLink()
        {
            Assert.Equal(HttpStatusCode.Accepted, (await client.PostAsJsonAsync(path + "forgot-password", new ForgotRequest("owner"))).StatusCode);
            return sink.Last!;
        }
        var expired = await RequestLink();
        clock.Offset = TimeSpan.FromMinutes(61);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(path + "reset-password/validate", new TokenRequest(expired))).StatusCode);
        clock.Offset = TimeSpan.Zero;
        var token = await RequestLink();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync(path + "reset-password/validate", new TokenRequest(token))).StatusCode);
        var next = NewSecret();
        var reset = new ResetRequest(token, next, next);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync(path + "reset-password", reset),
            client.PostAsJsonAsync(path + "reset-password", reset));
        Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(attempts, r => r.StatusCode == HttpStatusCode.BadRequest);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Login(pass)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login(next)).StatusCode);
        clock.Offset = TimeSpan.FromMinutes(16);
        var afterLock = await Login(next);
        afterLock.EnsureSuccessStatusCode();
        clock.Offset = TimeSpan.Zero;
        var session = (await (await Login(next)).Content.ReadFromJsonAsync<AccessResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(path + "logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path + "me")).StatusCode);
    }
}
