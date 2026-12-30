using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.UnitTests;

public class AccessTests
{
    private readonly Guid clinic = Guid.NewGuid();
    private readonly Guid doctor = Guid.NewGuid();
    private readonly Guid patient = Guid.NewGuid();

    [Fact]
    public void OwnershipDoesNotOverrideDoctorAssignment()
    {
        var owner = new TenantMembership(clinic, doctor, "owner", MemberRole.Doctor, true);
        Assert.True(owner.CanReadPatient(clinic, patient, doctor));
        Assert.False(owner.CanReadPatient(clinic, patient, null));
        Assert.False(owner.CanReadPatient(clinic, patient, Guid.NewGuid()));
        Assert.False(owner.CanReadPatient(Guid.NewGuid(), patient, doctor));
        Assert.True(owner.CanCreateStaff(clinic, MemberRole.Secretary));
        Assert.True(owner.CanCreateStaff(clinic, MemberRole.Doctor));
        Assert.False(owner.CanCreateStaff(clinic, MemberRole.Patient));
        Assert.False(owner.CanCreateStaff(Guid.NewGuid(), MemberRole.Doctor));
    }

    [Fact]
    public void SecretaryHasNoChartAccessAndPatientOnlySeesSelf()
    {
        var secretary = new TenantMembership(clinic, Guid.NewGuid(), "staff", MemberRole.Secretary);
        var member = new TenantMembership(clinic, patient, "patient", MemberRole.Patient);
        Assert.False(secretary.CanReadPatient(clinic, patient, doctor));
        Assert.False(secretary.CanCreateStaff(clinic, MemberRole.Doctor));
        Assert.True(member.CanReadPatient(clinic, patient, doctor));
        Assert.False(member.CanReadPatient(clinic, Guid.NewGuid(), doctor));
        Assert.False(member.CanReadPatient(Guid.NewGuid(), patient, doctor));
        Assert.Throws<ArgumentException>(() => new TenantMembership(clinic, patient, "x", MemberRole.Patient, true));
    }

    [Theory]
    [InlineData("clinic-a", true)]
    [InlineData("a.b", false)]
    [InlineData("a-", false)]
    [InlineData("-b", false)]
    [InlineData("", false)]
    public void SlugsUseOneDnsLabel(string slug, bool expected) =>
        Assert.Equal(expected, Tenant.ValidSlug(slug));
}
