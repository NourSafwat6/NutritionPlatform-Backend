using NutritionPlatform.Application.Authentication;

namespace NutritionPlatform.UnitTests;

public class PasswordTests
{
    [Theory]
    [InlineData("Upper123", true)]
    [InlineData("lower12!", true)]
    [InlineData("abcdefg1", false)]
    [InlineData("NoNumber!", false)]
    [InlineData("Short1!", false)]
    [InlineData("كلمةمرور١!", true)]
    public void MatchesDisplayedRules(string example, bool expected)
    {
        Assert.Equal(expected, PasswordPolicy.Accepts(example, example));
        Assert.False(PasswordPolicy.Accepts(example, example + "x"));
    }
}
