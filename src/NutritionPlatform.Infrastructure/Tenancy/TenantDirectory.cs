using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Infrastructure.Tenancy;

// Separate, internal bootstrap surface. Never expose unscoped sets to business handlers.
internal sealed class Catalog(DbContextOptions<Catalog> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        Configure(builder);
        // Bootstrap-only inserts share the application's EF mappings.
        Persistence.PlatformModel.ConfigureDefaults(builder);
    }

    internal static void Configure(ModelBuilder builder)
    {
        var tenants = builder.Entity<Tenant>();
        tenants.ToTable("Tenants");
        tenants.HasKey(t => t.TenantId);
        tenants.Property(t => t.TenantId).ValueGeneratedNever();
        tenants.Property(t => t.Slug).HasMaxLength(63);
        tenants.HasIndex(t => t.Slug).IsUnique();

        var users = builder.Entity<NutritionPlatform.Domain.Accounts.User>();
        users.ToTable("Users");
        users.HasKey(x => new { x.TenantId, x.Id });
        users.Property(x => x.Version).IsRowVersion();
        users.Property(x => x.SecurityStamp).HasMaxLength(128);
        users.HasOne<Tenant>().WithMany().HasForeignKey(x => x.TenantId).OnDelete(DeleteBehavior.Restrict);

        var members = builder.Entity<TenantMembership>();
        members.ToTable("TenantMemberships");
        members.HasKey(m => new { m.TenantId, m.UserId });
        members.Property(m => m.DisplayName).HasMaxLength(200);
        members.HasOne(m => m.Account).WithOne().HasForeignKey<TenantMembership>(m => new { m.TenantId, m.UserId })
            .OnDelete(DeleteBehavior.Restrict);
        members.HasOne<TenantMembership>().WithMany().HasForeignKey(m => new { m.TenantId, m.DefaultDoctorId })
            .OnDelete(DeleteBehavior.Restrict);
        members.ToTable(t => t.HasCheckConstraint("CK_Membership_Role",
            "[Role] IN (1,2,3) AND ([IsTenantOwner]=0 OR [Role]=1) AND ([DefaultDoctorId] IS NULL OR [Role]=2)"));
        members.Property(m => m.NormalizedUsername).HasMaxLength(256);
        members.HasIndex(m => new { m.TenantId, m.NormalizedUsername }).IsUnique();
        members.HasOne<Tenant>().WithMany().HasForeignKey(m => m.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class TenantDirectory(Catalog catalog) : ITenantDirectory
{
    public Task<PublicBranding?> BrandingAsync(string slug, CancellationToken token) =>
        catalog.Set<Tenant>().Where(t => t.Slug == slug)
            .Select(t => new PublicBranding(t.ClinicName, t.DisplayName, t.LogoUrl,
                t.PrimaryColor, t.SecondaryColor, t.DefaultLanguage)).SingleOrDefaultAsync(token);

    public Task<TenantMembership?> ResolveAsync(string slug, Guid tenantId, Guid userId,
        CancellationToken token) =>
        (from t in catalog.Set<Tenant>()
         join m in catalog.Set<TenantMembership>() on t.TenantId equals m.TenantId
         where t.Slug == slug && t.TenantId == tenantId && m.UserId == userId
         select m).AsNoTracking().SingleOrDefaultAsync(token);
}

// Only the offline operator entry point has access to this operation.
public static class TenantProvisioning
{
    public static async Task<Guid> CreateAsync(string connection, Tenant clinic, Guid ownerUserId,
        string username, CancellationToken token = default)
    {
        clinic.Validate();
        var owner = new TenantMembership(clinic.TenantId, ownerUserId, username, MemberRole.Doctor, true);
        var options = new DbContextOptionsBuilder<Catalog>().UseSqlServer(connection).Options;
        await using var catalog = new Catalog(options);
        catalog.AddRange(clinic, owner);
        ClinicDefaults.AddTo(catalog, clinic.TenantId);
        await catalog.SaveChangesAsync(token);
        return clinic.TenantId;
    }
}
