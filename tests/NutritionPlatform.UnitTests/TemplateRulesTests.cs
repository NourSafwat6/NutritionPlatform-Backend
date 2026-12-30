using NutritionPlatform.Application.Templates;

namespace NutritionPlatform.UnitTests;

public sealed class TemplateRulesTests
{
    [Theory]
    [InlineData("إنقاص وزن", "cut")]
    [InlineData("تثبيت وزن", "hold")]
    [InlineData("تغذية علاجية", "b1")]
    [InlineData("زيادة وزن", "hold")]
    public void SuggestsLikeRegistrationAndExcludesDrafts(string goal, string expected)
    {
        TemplateCard[] cards = [
            new("b1", "تأسيس", 1900, null, null, true, null, null),
            new("cut", "تخسيس", 1650, null, null, true, null, null),
            new("hold", "تثبيت", 2100, null, null, true, null, null),
            new("draft", "مسودة", 2500, null, goal, false, null, null)
        ];
        Assert.Equal(expected, TemplateRules.Suggest(cards, goal)?.Id);
        Assert.Null(TemplateRules.Suggest([], goal));
    }

    [Fact]
    public void AllowsEmptyDraftButRejectsPublishingIt()
    {
        TemplateRules.Validate(new("مسودة", 0, null, null, []));
        Assert.Throws<TemplateError>(() => TemplateRules.RequireMeals([]));
    }
}
