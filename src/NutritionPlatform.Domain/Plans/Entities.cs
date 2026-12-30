using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Plans;

public sealed class ProgramDefinition : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required int DurationMonths { get; set; }
    public int? TotalDays { get; set; }
    public int? BlockCount { get; set; }
    public int? DaysPerBlock { get; set; }
    public required bool IsDefault { get; set; }
}

public sealed class NutritionPlan : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid ProgramDefinitionId { get; set; }
    public Guid? TemplateId { get; set; }
    public required string Status { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateTimeOffset? ApprovedAt { get; set; }
    public Guid? ApprovedById { get; set; }
    public decimal? Calories { get; set; }
    public decimal? Protein { get; set; }
    public decimal? Carbs { get; set; }
    public decimal? Fat { get; set; }
    public int? WaterCups { get; set; }
    public string? DoctorNote { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class PlanBlock : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PatientId { get; set; }
    public required Guid NutritionPlanId { get; set; }
    public required int BlockNumber { get; set; }
    public required int StartDay { get; set; }
    public required int EndDay { get; set; }
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public DateTimeOffset? UnlockedAt { get; set; }
    public Guid? UnlockedByUserId { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class PlanDay : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid BlockId { get; set; }
    public required int DayNumber { get; set; }
    public DateOnly? ScheduledDate { get; set; }
    public string? ImageUrl { get; set; }
}

public sealed class PlanMeal : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PlanDayId { get; set; }
    public required int Position { get; set; }
    public required string Title { get; set; }
    public required string TimeLabel { get; set; }
    public decimal? Calories { get; set; }
    public string? Sides { get; set; }
    public string? ImageUrl { get; set; }
}

public sealed class MealOption : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid MealId { get; set; }
    public required int Position { get; set; }
    public required string Text { get; set; }
    public required string GramsLabel { get; set; }
    public string? ImageUrl { get; set; }
    public required bool IsVerified { get; set; }
}

public sealed class MealIngredient : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid OptionId { get; set; }
    public required Guid FoodId { get; set; }
    public required decimal Grams { get; set; }
    public required string FoodName { get; set; }
    public required decimal CaloriesPer100g { get; set; }
    public required decimal ProteinPer100g { get; set; }
    public required decimal CarbsPer100g { get; set; }
    public required decimal FatPer100g { get; set; }
}

public sealed class PatientMealChoice : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid MealId { get; set; }
    public required Guid OptionId { get; set; }
    public required DateTimeOffset SelectedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class PlanVersion : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid NutritionPlanId { get; set; }
    public required int Revision { get; set; }
    public required string SnapshotJson { get; set; }
    public required Guid CreatedById { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
}

public sealed class AIPlanGeneration : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid NutritionPlanId { get; set; }
    public Guid? BlockId { get; set; }
    public required Guid RequestedById { get; set; }
    public required DateTimeOffset RequestedAt { get; set; }
    public required string Status { get; set; }
    public string? DraftJson { get; set; }
    public Guid? ReviewedById { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}
