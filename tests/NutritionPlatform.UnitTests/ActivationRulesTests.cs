using NutritionPlatform.Application.Authentication;

namespace NutritionPlatform.UnitTests;

public sealed class ActivationRulesTests
{
    [Theory]
    [InlineData("001234", true)]
    [InlineData("1234567", false)]
    [InlineData("12345a", false)]
    [InlineData("12345", false)]
    public void CodeFormat(string input, bool valid) =>
        Assert.Equal(valid, ActivationRules.ValidCode(input));

    [Theory]
    [InlineData("ab", false)]
    [InlineData("a.b_9", true)]
    [InlineData("123", true)]
    [InlineData("test-user", false)]
    [InlineData("01234567890", false)]
    [InlineData("1234567890", false)]
    [InlineData("abcdefghijklmnopqrstu", false)]
    public void UsernameFormat(string input, bool valid) =>
        Assert.Equal(valid, ActivationRules.ValidUsername(input));

    [Fact]
    public void OnlyScreenPasswordRulesApplyAtActivation()
    {
        var letters = new string('a', 7);
        Assert.True(ActivationRules.ValidPassword(letters + '1'));
        Assert.False(ActivationRules.ValidPassword(letters + 'a'));
        Assert.False(ActivationRules.ValidPassword(letters[..6] + '1'));
    }
}
