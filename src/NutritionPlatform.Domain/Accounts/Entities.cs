using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Accounts;

public sealed class User : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public string? PasswordHash { get; set; }
    public string? SecurityStamp { get; set; }
    public int FailedAttempts { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class UserSession : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; set; }
    public required string RefreshTokenHash { get; set; }
    public Guid FamilyId { get; set; } = Guid.NewGuid();
    public bool Persistent { get; set; }
    public string? Device { get; set; }
    public required DateTimeOffset IssuedAt { get; set; }
    public required DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public Guid? ReplacedById { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class PasswordResetToken : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; set; }
    public required string TokenHash { get; set; }
    public byte[] Version { get; private set; } = [];
    public required DateTimeOffset IssuedAt { get; set; }
    public required DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

public sealed class UserSetting : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; set; }
    public required string Language { get; set; }
    public required bool Meals { get; set; }
    public required bool Water { get; set; }
    public required bool FollowUp { get; set; }
    public required bool DoctorMessages { get; set; }
    public required bool Tips { get; set; }
}

public sealed class AuditLog : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? ActorId { get; set; }
    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public required DateTimeOffset OccurredAt { get; set; }
    public string? CorrelationId { get; set; }
}

public sealed class PrivacyRequest : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid UserId { get; set; }
    public required string Kind { get; set; }
    public required string Status { get; set; }
    public required DateTimeOffset RequestedAt { get; set; }
    public Guid? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}
