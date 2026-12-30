using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Plans;
using NutritionPlatform.Domain.Tracking;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.IntegrationTests;

internal static class SchemaChecks
{
    internal static async Task VerifyAsync(AppDbContext db, Guid tenant, Guid doctor, Guid foreignDoctor)
    {
        Assert.Equal(39, db.Model.GetEntityTypes().Count());
        Assert.Equal(11, await db.Set<HealthCondition>().CountAsync());
        var program = await db.Set<ProgramDefinition>().SingleAsync(x => x.IsDefault);
        Assert.Equal(120, program.TotalDays);
        Assert.Equal(10, program.BlockCount);
        Assert.Equal(12, program.DaysPerBlock);

        Patient Intake(Guid assignedDoctor) => new()
        {
            TenantId = tenant, AssignedDoctorId = assignedDoctor, CreatedByUserId = doctor,
            FullName = "Synthetic", PhoneNumber = "00000000000", Gender = PatientGender.Female,
            Goal = "test", CreatedAt = DateTimeOffset.UtcNow
        };
        async Task Reject(object row, params int[] codes)
        {
            db.Add(row);
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains(Assert.IsType<SqlException>(ex.InnerException).Number, codes);
            db.ChangeTracker.Clear();
        }

        // FK rejects an existing member of the wrong clinic.
        await Reject(Intake(foreignDoctor), 547);
        var first = Intake(doctor);
        var second = Intake(doctor);
        db.AddRange(first, second);
        await db.SaveChangesAsync();
        Assert.Equal(2, await db.Set<Patient>().CountAsync(x => x.PhoneNumber == first.PhoneNumber));

        var plan = new NutritionPlan
        {
            TenantId = tenant, PatientId = first.Id, ProgramDefinitionId = program.Id,
            Status = "Draft", CreatedAt = DateTimeOffset.UtcNow
        };
        var block = new PlanBlock
        {
            TenantId = tenant, PatientId = first.Id, NutritionPlanId = plan.Id,
            BlockNumber = 1, StartDay = 1, EndDay = 12
        };
        var day = new PlanDay { TenantId = tenant, BlockId = block.Id, DayNumber = 1 };
        PlanMeal Meal(int position) => new()
        {
            TenantId = tenant, PlanDayId = day.Id, Position = position, Title = "Test", TimeLabel = "08:00"
        };
        var breakfast = Meal(1);
        var lunch = Meal(2);
        var option = new MealOption
        {
            TenantId = tenant, MealId = breakfast.Id, Position = 1,
            Text = "Synthetic", GramsLabel = "Test", IsVerified = false
        };
        db.AddRange(plan, block, day, breakfast, lunch, option);
        await db.SaveChangesAsync();
        await Reject(new PatientMealChoice
        {
            TenantId = tenant, MealId = lunch.Id, OptionId = option.Id, SelectedAt = DateTimeOffset.UtcNow
        }, 547);
        await Reject(new FollowUp
        {
            TenantId = tenant, PatientId = second.Id, BlockId = block.Id, DoctorId = doctor,
            VisitDate = new DateOnly(2026, 12, 29), Note = "Synthetic", CreatedAt = DateTimeOffset.UtcNow
        }, 547);

        var issued = DateTimeOffset.UtcNow;
        ActivationCode Code(int days) => new()
        {
            TenantId = tenant, PatientId = first.Id, CodeHash = Guid.NewGuid().ToString("N"),
            IssuedByUserId = doctor, IssuedAt = issued, ExpiresAt = issued.AddDays(days)
        };
        await Reject(Code(6), 547);
        db.Add(Code(7));
        await db.SaveChangesAsync();
        await Reject(Code(7), 2601, 2627);
        await Reject(new WaterLog
        {
            TenantId = tenant, PatientId = first.Id, LogDate = new DateOnly(2026, 12, 29),
            Cups = -1, UpdatedAt = DateTimeOffset.UtcNow
        }, 547);
    }
}
