using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Patients;

public enum PatientGender : byte { Male = 1, Female = 2 }

public sealed class Patient : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid? UserId { get; set; }
    public required Guid AssignedDoctorId { get; set; }
    public string TrackingStatus { get; set; } = "watch";
    public required string FullName { get; set; }
    public required string PhoneNumber { get; set; }
    public required PatientGender Gender { get; set; }
    public short? Age { get; set; }
    public decimal? HeightCm { get; set; }
    public decimal? InitialWeightKg { get; set; }
    public decimal? TargetWeightKg { get; set; }
    public required string Goal { get; set; }
    public string? AllergyDetails { get; set; }
    public string? HealthNotes { get; set; }
    public Guid? SelectedTemplateId { get; set; }
    public required Guid CreatedByUserId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class HealthCondition : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string GroupCode { get; set; }
}

public sealed class PatientCondition : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid ConditionId { get; set; }
}

public sealed class PatientFoodPreference : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid FoodId { get; set; }
}

public sealed class ActivationCode : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required string CodeHash { get; set; }
    public string? ProtectedCode { get; set; }
    public required Guid IssuedByUserId { get; set; }
    public required DateTimeOffset IssuedAt { get; set; }
    public required DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public string? RegistrationProofHash { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class RegistrationRequest : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string FullName { get; set; }
    public required string PhoneNumber { get; set; }
    public required string Source { get; set; }
    public short? Age { get; set; }
    public required string Goal { get; set; }
    public required string Status { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public Guid? DecidedById { get; set; }
    public Guid? AssignedDoctorId { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public Guid? PatientId { get; set; }
    public byte[] Version { get; private set; } = [];
}
