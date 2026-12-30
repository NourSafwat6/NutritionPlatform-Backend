using NutritionPlatform.Domain.Common;
using NutritionPlatform.Domain.Accounts;

namespace NutritionPlatform.Domain.Tenants;

public enum MemberRole { Doctor = 1, Secretary, Patient }

public sealed class TenantMembership : ITenantOwned
{
    private TenantMembership() { }

    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public User Account { get; private set; } = null!;
    public string DisplayName { get; private set; } = null!;
    public Guid? DefaultDoctorId { get; private set; }
    public string NormalizedUsername { get; private set; } = null!;
    public MemberRole Role { get; private set; }
    public bool IsTenantOwner { get; private set; }

    public TenantMembership(Guid tenantId, Guid userId, string username, MemberRole role, bool owner = false,
        Guid? defaultDoctorId = null, string? displayName = null)
    {
        if (tenantId == Guid.Empty || userId == Guid.Empty || string.IsNullOrWhiteSpace(username)
            || !Enum.IsDefined(role) || (owner && role != MemberRole.Doctor))
            throw new ArgumentException("Invalid membership.");
        TenantId = tenantId;
        UserId = userId;
        if (defaultDoctorId.HasValue && (role != MemberRole.Secretary || defaultDoctorId == Guid.Empty))
            throw new ArgumentException("Only secretaries can have a default doctor.");
        DefaultDoctorId = defaultDoctorId;
        Account = new User { TenantId = tenantId, Id = userId };
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? username.Trim() : displayName.Trim();
        NormalizedUsername = username.Trim().Normalize().ToUpperInvariant();
        Role = role;
        IsTenantOwner = owner;
    }

    public bool CanCreateStaff(Guid tenantId, MemberRole role) =>
        TenantId == tenantId && IsTenantOwner && Role == MemberRole.Doctor
        && role is MemberRole.Doctor or MemberRole.Secretary;

    public bool CanReadPatient(Guid tenantId, Guid patientUserId, Guid? assignedDoctorId) =>
        TenantId == tenantId && Role switch
        {
            MemberRole.Doctor => UserId == assignedDoctorId,
            MemberRole.Patient => UserId == patientUserId,
            _ => false
        };
}
