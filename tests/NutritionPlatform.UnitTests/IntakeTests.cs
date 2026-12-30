using NutritionPlatform.Application.Reception;

namespace NutritionPlatform.UnitTests;

public sealed class IntakeTests
{
    private static IntakeRequest Sample => new("Demo Name", "01012345678", "female", "إنقاص وزن",
        new HealthInput([], ["chicken-breast"]));

    [Theory]
    [InlineData("+20 10 12345678")]
    [InlineData("1012345678")]
    [InlineData("01012345678")]
    public void NormalizesLocalPhonesAndAllowsBlankMeasures(string phone)
    {
        var patient = (Sample with { Phone = phone, Height = "" }).PatientFor(
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow);
        Assert.Equal("01012345678", patient.PhoneNumber);
        Assert.Null(patient.HeightCm);
        Assert.Null(patient.Age);
        Assert.Null(patient.InitialWeightKg);
    }

    [Fact]
    public void RejectsInvalidForm()
    {
        IntakeRequest[] invalid = [Sample with { Name = "a b" }, Sample with { Name = "name1" },
            Sample with { Phone = "01312345678" }, Sample with { Gender = "" },
            Sample with { Health = new([], []) }, Sample with { Age = "-1" },
            Sample with { Height = "0" }, Sample with { Weight = "not numeric" }];
        foreach (var item in invalid)
            Assert.Equal(400, Assert.Throws<ReceptionError>(() => item.PatientFor(
                Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow)).Status);
    }
}
