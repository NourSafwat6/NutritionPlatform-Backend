using NutritionPlatform.Application.Foods;

namespace NutritionPlatform.UnitTests;

public sealed class FoodRulesTests
{
    private static readonly FoodInput Sample = new("sample", "Sample", "protein", 165, 31, 0, 3.6m);

    [Fact]
    public void KeepsExactValuesAndRoundsOnlyTheDisplay()
    {
        var result = FoodRules.Calculate(Sample, 150);
        Assert.Equal(new Nutrients(247.5m, 46.5m, 0m, 5.4m), result.Exact);
        Assert.Equal(new Nutrients(248m, 47m, 0m, 5m), result.Display);
        Assert.Equal(0.00165m, FoodRules.Calculate(Sample, 0.001m).Exact.Kcal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10000000)]
    public void RejectsInvalidWeights(int grams) =>
        Assert.Equal(400, Assert.Throws<FoodError>(() => FoodRules.Calculate(Sample, grams)).Status);

    [Fact]
    public void RejectsInvalidFoodValues()
    {
        FoodInput[] invalid = [Sample with { Fat = -1 }, Sample with { Kcal = 1.2345m },
            Sample with { Name = " " }, Sample with { Id = "categories" }, Sample with { Id = "a/b" },
            Sample with { ImageUrl = "file:///example" }];
        foreach (var item in invalid) Assert.Throws<FoodError>(() => FoodRules.Validate(item));
    }
}
