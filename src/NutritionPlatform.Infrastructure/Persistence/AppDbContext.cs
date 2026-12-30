using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Domain.Common;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Tenancy;

namespace NutritionPlatform.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : DbContext(options)
{
    public Guid CurrentTenantId => tenant.RequireTenantId();

    private TenantMembership? enrollment;

    internal void EnrollPatient(TenantMembership member, Patient patient, ActivationCode code, DateTimeOffset now)
    {
        if (enrollment != null || member.Role != MemberRole.Patient || member.IsTenantOwner ||
            member.TenantId != CurrentTenantId || patient.TenantId != CurrentTenantId ||
            code.TenantId != CurrentTenantId || code.PatientId != patient.Id ||
            Entry(patient).State != EntityState.Unchanged || Entry(code).State != EntityState.Unchanged ||
            patient.UserId != null || code.UsedAt != null || code.RevokedAt != null ||
            code.IssuedAt > now || code.ExpiresAt <= now)
            throw new UnauthorizedAccessException("Invalid enrollment.");
        patient.UserId = member.UserId;
        patient.UpdatedAt = now;
        code.UsedAt = now;
        enrollment = member;
        Add(member);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.AddInterceptors(TenantQueryGuard.Instance);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        Catalog.Configure(modelBuilder);
        PlatformModel.Configure(modelBuilder);
        foreach (var type in modelBuilder.Model.GetEntityTypes().Where(t => !t.IsOwned()))
        {
            if (!typeof(ITenantOwned).IsAssignableFrom(type.ClrType) ||
                type.FindPrimaryKey()?.Properties.Any(p => p.Name == nameof(ITenantOwned.TenantId)) != true)
                throw new InvalidOperationException("Each tenant root requires a tenant-scoped key.");
            var param = System.Linq.Expressions.Expression.Parameter(type.ClrType, "entity");
            var condition = System.Linq.Expressions.Expression.Equal(
                System.Linq.Expressions.Expression.Property(param, nameof(ITenantOwned.TenantId)),
                System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Constant(this), nameof(CurrentTenantId)));
            modelBuilder.Entity(type.ClrType).HasQueryFilter("TenantScope",
                System.Linq.Expressions.Expression.Lambda(condition, param));
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ValidateWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ValidateWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ValidateWrites()
    {
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries<ITenantOwned>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            if (entry.Entity.TenantId != CurrentTenantId ||
                entry.Property(e => e.TenantId).OriginalValue != CurrentTenantId)
                throw new UnauthorizedAccessException("Tenant mismatch.");
            if (entry.Entity is Tenant)
                throw new UnauthorizedAccessException("Clinic changes require administrative access.");
            if (entry.Entity is TenantMembership member &&
                (entry.State != EntityState.Added || member.IsTenantOwner ||
                 (!ReferenceEquals(member, enrollment) &&
                  (tenant is not TenantContext scope ||
                   scope.Member?.CanCreateStaff(CurrentTenantId, member.Role) != true))))
                throw new UnauthorizedAccessException("Staff management denied.");
        }
    }
}
