using System.ComponentModel.DataAnnotations;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Application.Authentication;

public sealed record LoginRequest([MaxLength(256)] string Username, [MaxLength(1024)] string Password,
    string Role, bool RememberMe = false);
public sealed record ForgotRequest([MaxLength(256)] string Identifier);
public record TokenRequest([MaxLength(256)] string Token);
public sealed record ResetRequest([MaxLength(256)] string Token, [MaxLength(1024)] string NewPassword,
    [MaxLength(1024)] string ConfirmPassword);
public sealed record ChangeRequest([MaxLength(1024)] string CurrentPassword, [MaxLength(1024)] string NewPassword,
    [MaxLength(1024)] string ConfirmPassword);
public sealed record Profile(string Username, string DisplayName, string Role, Guid? PatientId);
public sealed record SessionInfo(Guid Id, string? Device, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, bool Current);
public sealed record LoginResult(Profile Profile, Guid UserId, Guid TenantId, Guid FamilyId,
    string Refresh, DateTimeOffset ExpiresAt, bool Persistent);
public sealed record AccessResponse(string AccessToken, DateTimeOffset ExpiresAt, string Username,
    string DisplayName, string Role, Guid? PatientId);

public interface IPasswords
{
    string Hash(User user, string password);
    bool Matches(User? user, string password);
}

// Only a test sink is registered until recovery delivery and ownership are approved.
public interface IRecoveryDelivery
{
    bool Enabled { get; }
    Task DeliverAsync(Guid tenantId, Guid userId, string token, DateTimeOffset expiresAt);
}

public sealed class AuthSettings
{
    public int AccessMinutes { get; init; } = 15;
    public int SessionHours { get; init; } = 8;
    public int PatientDays { get; init; } = 30;
    public int StaffDays { get; init; } = 7;
    public int LockMinutes { get; init; } = 15;
    public int MaxFailures { get; init; } = 5;
    public int ResetMinutes { get; init; } = 60;
}

public static class PasswordPolicy
{
    public static bool Accepts(string password, string confirm) =>
        password == confirm && password.Length is >= 8 and <= 1024 && password.Any(char.IsDigit)
        && password.Any(c => char.IsUpper(c) || char.IsSymbol(c) || char.IsPunctuation(c));
}

public interface IAccountService
{
    Task<VerifiedIntake> ValidateAsync(string slug, string code, CancellationToken ct);
    Task<LoginResult> ActivateAsync(string slug, Guid codeId, ActivatePatient input, string? device, CancellationToken ct);
    Task<LoginResult?> LoginAsync(string slug, LoginRequest request, string? device);
    Task<LoginResult?> RotateAsync(string slug, string token);
    Task<bool> IsActiveAsync(Guid user, Guid family, string role);
    Task<Profile?> MeAsync(Guid user);
    Task<List<SessionInfo>> SessionsAsync(Guid user, Guid current);
    Task RevokeAsync(Guid user, Guid? family);
    Task RequestResetAsync(string slug, string identifier);
    Task<DateTimeOffset?> ValidateAsync(string slug, string token);
    Task<bool> ResetAsync(string slug, ResetRequest request);
    Task<bool> ChangeAsync(Guid user, ChangeRequest request);
}
