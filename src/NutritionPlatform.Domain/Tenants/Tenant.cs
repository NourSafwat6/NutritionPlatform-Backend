using System.Text.RegularExpressions;
using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Tenants;

public sealed class Tenant : ITenantOwned
{
    public Guid TenantId { get; private init; } = Guid.NewGuid();
    public required string Slug { get; init; }
    public required string ClinicName { get; init; }
    public required string DisplayName { get; init; }
    public string? LogoUrl { get; init; }
    public string? PrimaryColor { get; init; }
    public string? SecondaryColor { get; init; }
    public string? Phone { get; init; }
    public string? Address { get; init; }
    public string? Email { get; init; }
    public required string TimeZoneId { get; init; }
    public required string DefaultLanguage { get; init; }

    public static bool ValidSlug(string slug) =>
        Regex.IsMatch(slug, @"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z");

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Slug) || !ValidSlug(Slug) ||
            string.IsNullOrWhiteSpace(ClinicName) || string.IsNullOrWhiteSpace(DisplayName) ||
            string.IsNullOrWhiteSpace(DefaultLanguage) || string.IsNullOrWhiteSpace(TimeZoneId) ||
            !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out _) ||
            (LogoUrl != null && (!Uri.TryCreate(LogoUrl, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length > 0)) ||
            new[] { PrimaryColor, SecondaryColor }.Any(c =>
                c != null && !Regex.IsMatch(c, @"\A#[0-9a-fA-F]{6}\z")))
            throw new ArgumentException("Invalid clinic settings.");
    }
}
