using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Application.Abstractions;

public sealed record PublicBranding(string ClinicName, string DisplayName, string? LogoUrl,
    string? PrimaryColor, string? SecondaryColor, string DefaultLanguage);

public interface ITenantDirectory
{
    Task<PublicBranding?> BrandingAsync(string slug, CancellationToken token);
    Task<TenantMembership?> ResolveAsync(string slug, Guid tenantId, Guid userId, CancellationToken token);
}

public sealed class TenantContext : ITenantContext
{
    public TenantMembership? Member { get; private set; }
    public Guid? TenantId => Member?.TenantId;

    public async Task<bool> BindAsync(ITenantDirectory directory, string slug, Guid tenantId,
        Guid userId, CancellationToken token)
    {
        if (Member != null) throw new InvalidOperationException("Tenant already bound.");
        if (!Tenant.ValidSlug(slug) || userId == Guid.Empty || tenantId == Guid.Empty) return false;

        var member = await directory.ResolveAsync(slug, tenantId, userId, token);
        if (member == null || member.TenantId != tenantId || member.UserId != userId) return false;
        Member = member;
        return true;
    }
}
