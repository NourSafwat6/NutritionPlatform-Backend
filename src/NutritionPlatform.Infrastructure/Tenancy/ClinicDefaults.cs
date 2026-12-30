using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Plans;

namespace NutritionPlatform.Infrastructure.Tenancy;

internal static class ClinicDefaults
{
    // Stable frontend codes. Nutritional values and medical rules are not seeded.
    private static readonly (string Code, string Label, string Group)[] Conditions =
    [
        ("diabetes", "سكري", "chronic"),
        ("pressure", "ضغط", "chronic"),
        ("cholesterol", "كوليسترول", "chronic"),
        ("thyroid", "الغدة الدرقية", "chronic"),
        ("kidney", "قصور كلى", "chronic"),
        ("liver", "قصور كبد", "chronic"),
        ("ibs", "القولون العصبي", "digestive"),
        ("reflux", "حموضة/ارتجاع", "digestive"),
        ("allergy", "حساسية غذائية", "other"),
        ("foodPhobia", "فوبيا أو نفور من أكل معين", "other"),
        ("pregnancy", "حمل/رضاعة", "other")
    ];

    internal static void AddTo(Microsoft.EntityFrameworkCore.DbContext catalog, Guid tenantId)
    {
        foreach (var condition in Conditions)
            catalog.Add(new HealthCondition
            {
                TenantId = tenantId, Code = condition.Code, Name = condition.Label, GroupCode = condition.Group
            });
        catalog.Add(new ProgramDefinition
        {
            TenantId = tenantId, Code = "4m", Name = "٤ شهور", DurationMonths = 4,
            TotalDays = 120, BlockCount = 10, DaysPerBlock = 12, IsDefault = true
        });
    }
}
