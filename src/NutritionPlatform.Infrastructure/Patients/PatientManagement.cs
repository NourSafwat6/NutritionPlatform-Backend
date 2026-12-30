using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Application.Patients;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Plans;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Domain.Tracking;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.Infrastructure.Patients;

internal sealed class PatientManagement(AppDbContext db, TenantContext scope, TimeProvider clock) : IPatientManagement
{
    private Guid UserId(MemberRole role) => scope.Member is { } actor && actor.Role == role
        ? actor.UserId : throw new ReceptionError(403, "forbidden");

    private IQueryable<Patient> Assigned()
    {
        var doctor = UserId(MemberRole.Doctor);
        return db.Set<Patient>().AsNoTracking().Where(p => p.AssignedDoctorId == doctor);
    }

    private IQueryable<Patient> Own()
    {
        var user = UserId(MemberRole.Patient);
        return db.Set<Patient>().AsNoTracking().Where(p => p.UserId == user);
    }

    private IQueryable<RegistrationRequest> Inbox()
    {
        var doctor = UserId(MemberRole.Doctor);
        return db.Set<RegistrationRequest>().Where(r => r.AssignedDoctorId == doctor);
    }

    private static Registration Map(RegistrationRequest r) =>
        new(r.Id, r.FullName, r.PhoneNumber, r.Age, r.Goal, r.Source, r.Status, r.PatientId);

    public async Task<Registration[]> Requests(string status, CancellationToken ct)
    {
        if (status is not ("pending" or "accepted" or "rejected"))
            throw new ReceptionError(400, "invalid_status");
        var rows = await Inbox().AsNoTracking().Where(r => r.Status == status)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync(ct);
        return rows.Select(Map).ToArray();
    }

    public async Task<Registration> Decide(Guid id, bool accept, CancellationToken ct)
    {
        var row = await Inbox().SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new ReceptionError(404, "registration_not_found");
        if (row.Status != "pending" || row.DecidedAt != null || row.PatientId != null)
            throw new ReceptionError(409, "already_decided");
        row.Status = accept ? "accepted" : "rejected";
        row.DecidedById = UserId(MemberRole.Doctor);
        row.DecidedAt = clock.GetUtcNow();
        db.Add(new AuditLog { TenantId = db.CurrentTenantId, ActorId = row.DecidedById,
            Action = "Registration." + row.Status, EntityType = "RegistrationRequest",
            EntityId = id, OccurredAt = row.DecidedAt.Value });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ReceptionError(409, "record_changed"); }
        return Map(row);
    }

    public async Task<PatientPage> List(string? q, string filter, int page, int pageSize, CancellationToken ct)
    {
        if (filter is not ("all" or "watch" or "on-track" or "late"))
            throw new ReceptionError(400, "invalid_filter");
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize)
            throw new ReceptionError(400, "invalid_page");
        var query = Assigned();
        var total = await query.CountAsync(ct);
        var needs = await query.CountAsync(x => x.TrackingStatus != "on-track", ct);
        if (filter != "all") query = query.Where(x => x.TrackingStatus == filter);
        var term = q?.Trim();
        if (!string.IsNullOrEmpty(term)) query = query.Where(x => x.FullName.Contains(term));
        var matching = await query.CountAsync(ct);
        var slice = query.OrderByDescending(x => x.CreatedAt).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize);
        var rows = await Rows(slice, ct);
        return new(rows.Select(x => x.Row).ToArray(), total, needs, matching);
    }

    private sealed record WithProgram(PatientRow Row, ProgramDefinition? Program);

    private async Task<WithProgram[]> Rows(IQueryable<Patient> query, CancellationToken ct)
    {
        var patients = await query.Select(p => new { p.Id, p.FullName, p.PhoneNumber, p.Gender,
            p.TrackingStatus, p.UserId }).ToArrayAsync(ct);
        if (patients.Length == 0) return [];
        var ids = patients.Select(x => x.Id).ToArray();
        var zone = await db.Set<Tenant>().Select(t => t.TimeZoneId).SingleAsync(ct);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(),
            TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
        var programs = await db.Set<ProgramDefinition>().AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var standard = programs.Values.FirstOrDefault(p => p.IsDefault);
        var plans = await db.Set<NutritionPlan>().AsNoTracking()
            .Where(p => ids.Contains(p.PatientId) && p.ApprovedAt != null && p.StartDate <= today)
            .OrderByDescending(p => p.StartDate).ThenByDescending(p => p.ApprovedAt)
            .Select(p => new { p.Id, p.PatientId, p.ProgramDefinitionId, p.StartDate }).ToListAsync(ct);
        var planIds = plans.Select(x => x.Id).ToArray();
        var opened = await db.Set<PlanBlock>().AsNoTracking()
            .Where(x => planIds.Contains(x.NutritionPlanId) && x.UnlockedAt != null && x.StartDate <= today)
            .OrderByDescending(x => x.BlockNumber).ToListAsync(ct);
        var logs = await db.Set<FoodLog>().Where(l => ids.Contains(l.PatientId))
            .GroupBy(l => l.PatientId).Select(g => new { Id = g.Key, At = g.Max(l => l.LoggedAt) })
            .ToDictionaryAsync(x => x.Id, x => (DateTimeOffset?)x.At, ct);
        return patients.Select(p =>
        {
            var plan = plans.FirstOrDefault(x => x.PatientId == p.Id);
            var program = plan == null ? standard : programs.GetValueOrDefault(plan.ProgramDefinitionId);
            var active = opened.FirstOrDefault(x => x.NutritionPlanId == plan?.Id);
            int? day = active?.StartDate is DateOnly start
                ? Application.Plans.PlanRules.CurrentDay(active.StartDay, active.EndDay, start, today) : null;
            int? block = active?.BlockNumber;
            var row = new PatientRow(p.Id, p.FullName, p.PhoneNumber, p.Gender == PatientGender.Female ? "female" : "male",
                p.TrackingStatus, day, block, plan == null ? 0 : null, logs.GetValueOrDefault(p.Id),
                null, p.UserId != null);
            return new WithProgram(row, program);
        }).ToArray();
    }

    public async Task<PatientProfile> Profile(Guid? id, CancellationToken ct)
    {
        var query = id.HasValue ? Assigned().Where(p => p.Id == id.Value) : Own();
        var patient = await query.SingleOrDefaultAsync(ct) ?? throw new ReceptionError(404, "patient_not_found");
        var result = (await Rows(query, ct)).SingleOrDefault() ?? throw new ReceptionError(404, "patient_not_found");
        var conditions = await (from c in db.Set<PatientCondition>()
                                join h in db.Set<HealthCondition>() on c.ConditionId equals h.Id
                                where c.PatientId == patient.Id orderby h.Code select h.Code).ToArrayAsync(ct);
        var foods = await db.Set<Food>().OrderBy(f => f.Code).Select(f => new
        {
            f.Code, Liked = db.Set<PatientFoodPreference>().Any(l => l.PatientId == patient.Id && l.FoodId == f.Id)
        }).ToListAsync(ct);
        var health = new Health(conditions, patient.AllergyDetails, patient.HealthNotes,
            foods.Where(x => x.Liked).Select(x => x.Code).ToArray(),
            foods.Where(x => !x.Liked).Select(x => x.Code).ToArray());
        var template = await db.Set<PlanTemplate>().Where(x => x.Id == patient.SelectedTemplateId)
            .Select(x => new { x.Code, x.Name }).SingleOrDefaultAsync(ct);
        var followUps = await db.Set<FollowUp>().CountAsync(x => x.PatientId == patient.Id, ct);
        var weight = await db.Set<Measurement>().Where(m => m.PatientId == patient.Id && m.Kind == "weight" && m.Unit == "kg")
            .OrderByDescending(m => m.MeasuredAt).Select(m => (decimal?)m.Value).FirstOrDefaultAsync(ct);
        return new(result.Row, patient.Age, patient.Goal, patient.HeightCm, weight ?? patient.InitialWeightKg,
            patient.InitialWeightKg, patient.TargetWeightKg, template?.Code, template?.Name, health,
            result.Program?.TotalDays, result.Program?.BlockCount, result.Program?.DaysPerBlock, followUps);
    }

    public async Task<Preferences> Settings(Preferences? input, CancellationToken ct)
    {
        var user = UserId(MemberRole.Patient);
        if (!await Own().AnyAsync(ct)) throw new ReceptionError(404, "patient_not_found");
        var row = await db.Set<UserSetting>().SingleOrDefaultAsync(s => s.UserId == user, ct);
        if (input == null)
            return row == null ? Preferences.Defaults : new(row.Language, row.Meals, row.Water,
                row.FollowUp, row.DoctorMessages, row.Tips);
        if (input.Language is not ("ar" or "en")) throw new ReceptionError(400, "invalid_language");
        if (row == null)
        {
            row = new UserSetting { TenantId = db.CurrentTenantId, UserId = user, Language = input.Language,
                Meals = input.Meals, Water = input.Water, FollowUp = input.Followup,
                DoctorMessages = input.Doctor, Tips = input.Tips };
            db.Add(row);
        }
        else
        {
            row.Language = input.Language;
            row.Meals = input.Meals;
            row.Water = input.Water;
            row.FollowUp = input.Followup;
            row.DoctorMessages = input.Doctor;
            row.Tips = input.Tips;
        }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        { throw new ReceptionError(409, "record_changed"); }
        return input;
    }
}
