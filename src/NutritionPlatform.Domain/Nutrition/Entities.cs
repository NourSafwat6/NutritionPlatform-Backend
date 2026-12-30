using NutritionPlatform.Domain.Common;

namespace NutritionPlatform.Domain.Nutrition;

public sealed class FoodCategory : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Code { get; set; }
    public required string Name { get; set; }
}

public sealed class Food : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid CategoryId { get; set; }
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required decimal CaloriesPer100g { get; set; }
    public required decimal ProteinPer100g { get; set; }
    public required decimal CarbsPer100g { get; set; }
    public required decimal FatPer100g { get; set; }
    public string? ImageUrl { get; set; }
    public required Guid CreatedByUserId { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class PlanTemplate : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Code { get; set; }
    public required string Name { get; set; }
    public string? Goal { get; set; }
    public string? Notes { get; set; }
    public required string Status { get; set; }
    public decimal? Calories { get; set; }
    public decimal? Protein { get; set; }
    public decimal? Carbs { get; set; }
    public decimal? Fat { get; set; }
    public int? WaterCups { get; set; }
    public required Guid CreatedById { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public byte[] Version { get; private set; } = [];
}

public sealed class TemplateMeal : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid TemplateId { get; set; }
    public required int Position { get; set; }
    public required string Title { get; set; }
    public required string TimeLabel { get; set; }
    public decimal? Calories { get; set; }
    public string? Sides { get; set; }
    public string? ImageUrl { get; set; }
}

public sealed class TemplateMealOption : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid TemplateMealId { get; set; }
    public required int Position { get; set; }
    public required string Text { get; set; }
    public required string GramsLabel { get; set; }
    public string? ImageUrl { get; set; }
    public required bool IsVerified { get; set; }
}

public sealed class TemplateIngredient : ITenantOwned
{
    public required Guid TenantId { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid TemplateOptionId { get; set; }
    public required Guid FoodId { get; set; }
    public required decimal Grams { get; set; }
}
