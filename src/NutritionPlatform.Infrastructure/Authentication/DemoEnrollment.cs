using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;
using NutritionPlatform.Infrastructure.Tenancy;

namespace NutritionPlatform.Infrastructure.Authentication;

// Never registered in the HTTP container. Run only from the explicit local operator command.
public static class DemoEnrollment
{
    private sealed class SeedDb(DbContextOptions<SeedDb> options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder model)
        {
            Catalog.Configure(model);
            PlatformModel.Configure(model);
        }
    }

    public static async Task RunAsync(string connection, IPasswords passwords, Dictionary<string,string> secrets)
    {
        var target = new SqlConnectionStringBuilder(connection);
        if (target.DataSource != "localhost" || target.InitialCatalog != "NutritionPlatformDb" ||
            !target.IntegratedSecurity || target.AttachDBFilename.Length != 0)
            throw new InvalidOperationException("Local development database required.");
        await using var db = new SeedDb(new DbContextOptionsBuilder<SeedDb>().UseSqlServer(connection).Options);
        foreach (var slug in new[] { "demo-a", "demo-b" })
        {
            var clinic = new Tenant { Slug = slug, ClinicName = slug, DisplayName = slug,
                TimeZoneId = "Africa/Cairo", DefaultLanguage = "ar" };
            clinic.Validate();
            var id = clinic.TenantId;
            db.Add(clinic);
            ClinicDefaults.AddTo(db, id);
            var doctor = Guid.NewGuid();
            foreach (var role in Enum.GetValues<MemberRole>())
            {
                var name = role.ToString().ToLowerInvariant();
                var pass = secrets[slug + "/" + name];
                if (!PasswordPolicy.Accepts(pass, pass)) throw new ArgumentException("Invalid demo credential.");
                var member = new TenantMembership(id, role == MemberRole.Doctor ? doctor : Guid.NewGuid(),
                    name, role, role == MemberRole.Doctor, role == MemberRole.Secretary ? doctor : null);
                member.Account.PasswordHash = passwords.Hash(member.Account, pass);
                db.Add(member);
                if (role == MemberRole.Patient)
                    db.Add(new Patient { TenantId = id, UserId = member.UserId, AssignedDoctorId = doctor,
                        CreatedByUserId = doctor, FullName = "Synthetic Patient", PhoneNumber = "00000000000",
                        Goal = "Demo", Gender = PatientGender.Female, CreatedAt = DateTimeOffset.UtcNow });
            }
        }
        await db.SaveChangesAsync();
    }
}
