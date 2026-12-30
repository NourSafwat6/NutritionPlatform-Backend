using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Tracking;

public sealed class FoodLog : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid FoodId { get; set; }
    public required string FoodName { get; set; }
    public required string MealSlot { get; set; }
    public required decimal Grams { get; set; }
    public string? Note { get; set; }
    public required decimal Calories { get; set; }
    public required decimal Protein { get; set; }
    public required decimal Carbs { get; set; }
    public required decimal Fat { get; set; }
    public required DateTimeOffset LoggedAt { get; set; }
    public required DateOnly LogDate { get; set; }
}

public sealed class WaterLog : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required DateOnly LogDate { get; set; }
    public required int Cups { get; set; }
    public required DateTimeOffset UpdatedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class FollowUp : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid BlockId { get; set; }
    public required Guid DoctorId { get; set; }
    public required DateOnly VisitDate { get; set; }
    public string? Title { get; set; }
    public required string Note { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
}

public sealed class Measurement : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public Guid? FollowUpId { get; set; }
    public required string Kind { get; set; }
    public required decimal Value { get; set; }
    public required string Unit { get; set; }
    public required DateTimeOffset MeasuredAt { get; set; }
}
