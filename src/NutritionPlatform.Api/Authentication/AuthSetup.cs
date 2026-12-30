using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Api.Authentication;

internal sealed class AccountPasswords : IPasswords
{
    private readonly PasswordHasher<User> hasher = new();
    private readonly User dummy = new() { TenantId = Guid.NewGuid() };
    public AccountPasswords() => dummy.PasswordHash = Hash(dummy, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
    public string Hash(User user, string password) => hasher.HashPassword(user, password);
    public bool Matches(User? user, string password)
    {
        var actual = user?.PasswordHash != null ? user : dummy;
        var result = hasher.VerifyHashedPassword(actual, actual.PasswordHash!, password);
        return actual != dummy && result != PasswordVerificationResult.Failed;
    }
}

internal sealed class DisabledDelivery : IRecoveryDelivery
{
    public bool Enabled => false;
    public Task DeliverAsync(Guid tenantId, Guid userId, string token, DateTimeOffset expiresAt) =>
        throw new InvalidOperationException("No recovery channel configured.");
}

public sealed class AccessTokens(SymmetricSecurityKey key, AuthSettings settings, TimeProvider clock)
{
    internal const string Issuer = "NutritionPlatform";
    internal const string Audience = "NutritionPlatform.Api";

    public AccessResponse Issue(LoginResult result)
    {
        var now = clock.GetUtcNow();
        var expiry = now.AddMinutes(settings.AccessMinutes);
        if (expiry > result.ExpiresAt) expiry = result.ExpiresAt;
        var profile = result.Profile;
        var jwt = new JwtSecurityToken(Issuer, Audience,
        [
            new Claim("sub", result.UserId.ToString()),
            new Claim("tenant_id", result.TenantId.ToString()),
            new Claim("sid", result.FamilyId.ToString()),
            new Claim("role", profile.Role),
            new Claim("jti", Guid.NewGuid().ToString("N"))
        ], now.UtcDateTime, expiry.UtcDateTime, new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new(new JwtSecurityTokenHandler().WriteToken(jwt), expiry, profile.Username,
            profile.DisplayName, profile.Role, profile.PatientId);
    }
}

internal static class AuthSetup
{
    public static void AddAccounts(this IServiceCollection services, IConfiguration config)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(config.GetSection("Auth").Get<AuthSettings>() ?? new AuthSettings());
        services.AddSingleton<IPasswords, AccountPasswords>();
        services.AddSingleton<IRecoveryDelivery, DisabledDelivery>();
        services.AddSingleton<AccessTokens>();
        services.AddSingleton(sp =>
        {
            var value = sp.GetRequiredService<IConfiguration>()["Jwt:SigningKey"];
            if (string.IsNullOrWhiteSpace(value) || Convert.FromBase64String(value).Length < 32)
                throw new InvalidOperationException("Configure Jwt:SigningKey with at least 32 random bytes.");
            return new SymmetricSecurityKey(Convert.FromBase64String(value));
        });
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<SymmetricSecurityKey>((options, key) =>
            {
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
                options.TokenValidationParameters = new()
                {
                    ValidateIssuerSigningKey = true, IssuerSigningKey = key,
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateIssuer = true, ValidIssuer = AccessTokens.Issuer,
                    ValidateAudience = true, ValidAudience = AccessTokens.Audience,
                    ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
                    NameClaimType = "sub", RoleClaimType = "role"
                };
            });
        services.AddAuthorization(options =>
        {
            foreach (var role in Enum.GetNames<MemberRole>())
                options.AddPolicy(role, policy => policy.RequireAuthenticatedUser().RequireRole(role));
        });
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.AddPolicy("accounts", http =>
            {
                var recovery = http.Request.Path.StartsWithSegments("/api/auth/forgot-password");
                var activation = http.Request.Path.StartsWithSegments("/api/auth/activate");
                var check = activation && http.Request.Path.StartsWithSegments("/api/auth/activate/validate");
                return RateLimitPartition.GetFixedWindowLimiter(
                    (http.Connection.RemoteIpAddress, http.Request.Host.Host.ToLowerInvariant(), recovery, activation, check),
                    _ => new FixedWindowRateLimiterOptions
                    {
                        Window = TimeSpan.FromMinutes(1), PermitLimit = recovery || check ? 5 : activation ? 10 : 60, QueueLimit = 0
                    });
            });
        });
    }

    public static async Task CheckSession(HttpContext http, RequestDelegate next)
    {
        if (http.GetEndpoint() is { } endpoint &&
            endpoint.Metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() == null)
        {
            if (!Guid.TryParse(http.User.FindFirstValue("sid"), out var family) ||
                !Guid.TryParse(http.User.FindFirstValue("sub"), out var user) ||
                !await http.RequestServices.GetRequiredService<IAccountService>()
                    .IsActiveAsync(user, family, http.User.FindFirstValue("role") ?? ""))
            {
                http.Response.StatusCode = 401;
                return;
            }
        }
        await next(http);
    }
}
