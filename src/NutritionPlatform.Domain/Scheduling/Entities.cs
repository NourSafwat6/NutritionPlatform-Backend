using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Scheduling;

public sealed class Appointment : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid DoctorId { get; set; }
    public required DateTimeOffset StartsAt { get; set; }
    public required string Title { get; set; }
    public required string Place { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class RescheduleRequest : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid AppointmentId { get; set; }
    public required Guid RequestedById { get; set; }
    public required DateTimeOffset RequestedAt { get; set; }
    public required string Status { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
}

public sealed class Notification : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required string Kind { get; set; }
    public required string Title { get; set; }
    public required string Body { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ReadAt { get; set; }
}

public sealed class SubscriptionPackage : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required decimal Price { get; set; }
    public required string Currency { get; set; }
    public required int DurationValue { get; set; }
    public required string DurationUnit { get; set; }
}

public sealed class PatientSubscription : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid PackageId { get; set; }
    public required DateOnly StartDate { get; set; }
    public required DateOnly EndDate { get; set; }
    public required string Status { get; set; }
    public required decimal Price { get; set; }
    public required string Currency { get; set; }
}
