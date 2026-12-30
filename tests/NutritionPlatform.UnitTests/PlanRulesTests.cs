using NutritionPlatform.Application.Plans;

namespace NutritionPlatform.UnitTests;

public class PlanRulesTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(11, 12)]
    [InlineData(12, 12)]
    [InlineData(150, 12)]
    public void TimeAloneNeverOpensAnotherBlock(int elapsed, int expected)
    {
        var start = new DateOnly(2026, 12, 25);
        Assert.Equal(expected, PlanRules.CurrentDay(1, 12, start, start.AddDays(elapsed)));
        Assert.Equal(expected + 12, PlanRules.CurrentDay(13, 24, start, start.AddDays(elapsed)));
    }

    [Fact]
    public void RejectsIncompleteMealsAndKeepsTextPortions()
    {
        PlanSlot meal = new("وجبة", "9 ص", 50.25m, [new("طعام", "حسب الوصف")]);
        Assert.Equal(100.5m, PlanRules.Validate([meal, meal]));
        Assert.Throws<PlanError>(() => PlanRules.Validate([meal with { Options = [] }]));
        Assert.Throws<PlanError>(() => PlanRules.Validate([meal with { Kcal = -1 }]));
        Assert.Throws<PlanError>(() => PlanRules.Validate([meal with { Options = [new("صنف", "")] }]));
    }
}
