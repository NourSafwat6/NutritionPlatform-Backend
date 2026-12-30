using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Application.Plans;
using NutritionPlatform.Application.Templates;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Plans;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.Infrastructure.Plans;

internal sealed partial class PlanService(AppDbContext db, TenantContext scope, TimeProvider clock, ITemplates templates) : IPlans
{
    private Guid TenantId => db.CurrentTenantId;
    private TenantMembership Actor => scope.Member ?? throw new PlanError(403, "forbidden");
    private static PlanError Missing() => new(404, "plan_not_found");

    private async Task<Patient> Resolve(Guid? id, CancellationToken ct)
    {
        var user = Actor.UserId;
        var query = db.Set<Patient>().AsNoTracking();
        query = Actor.Role switch
        {
            MemberRole.Doctor when id.HasValue => query.Where(p => p.AssignedDoctorId == user && p.Id == id),
            MemberRole.Patient when !id.HasValue => query.Where(p => p.UserId == user),
            _ => throw new PlanError(403, "forbidden")
        };
        return await query.SingleOrDefaultAsync(ct) ?? throw Missing();
    }

    private async Task<DateOnly> Today(CancellationToken ct)
    {
        var zone = await db.Set<Tenant>().Select(t => t.TimeZoneId).SingleAsync(ct);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(zone)).DateTime);
    }

    private Task<NutritionPlan?> Approved(Guid patient, CancellationToken ct) =>
        db.Set<NutritionPlan>().Where(p => p.PatientId == patient && p.ApprovedAt != null && p.StartDate != null)
            .OrderByDescending(p => p.StartDate).ThenByDescending(p => p.ApprovedAt).FirstOrDefaultAsync(ct);

    private sealed record State(NutritionPlan Plan, PlanBlock[] Blocks, PlanBlock Current, ProgramView View);
    private async Task<State> Load(NutritionPlan plan, CancellationToken ct)
    {
        var today = await Today(ct);
        var blocks = await db.Set<PlanBlock>().Where(b => b.NutritionPlanId == plan.Id)
            .OrderBy(b => b.BlockNumber).ToArrayAsync(ct);
        var current = blocks.TakeWhile(b => b.UnlockedAt != null && b.StartDate <= today).LastOrDefault() ?? throw Missing();
        var day = PlanRules.CurrentDay(current.StartDay, current.EndDay, current.StartDate!.Value, today);
        var view = new ProgramView(day, current.BlockNumber, blocks[^1].EndDay, blocks.Length,
            current.EndDay - current.StartDay + 1, current.BlockNumber, plan.StartDate!.Value,
            current.EndDate < today && current != blocks[^1],
            new(plan.Calories!.Value, plan.Protein, plan.Carbs, plan.Fat, plan.WaterCups));
        return new(plan, blocks, current, view);
    }

    private async Task<State> Read(Guid? id, CancellationToken ct) =>
        await Load(await Approved((await Resolve(id, ct)).Id, ct) ?? throw Missing(), ct);

    public async Task<ProgramView> Summary(CancellationToken ct) => (await Read(null, ct)).View;

    public async Task<BlockView> Block(Guid? id, int block, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var state = await Read(id, ct);
        var item = state.Blocks.SingleOrDefault(b => b.BlockNumber == block) ?? throw Missing();
        var locked = block > state.Current.BlockNumber;
        if (locked && id == null) throw Missing();
        var days = await Days(item.Id, null, ct);
        await tx.CommitAsync(ct);
        return new(block, item.StartDay, item.EndDay, locked, days);
    }

    public async Task<DayView> Day(int? day, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var state = await Read(null, ct);
        var number = day ?? state.View.Day;
        var block = state.Blocks.FirstOrDefault(b => b.BlockNumber <= state.Current.BlockNumber &&
            b.StartDay <= number && number <= b.EndDay) ?? throw Missing();
        var result = (await Days(block.Id, number, ct)).SingleOrDefault() ?? throw Missing();
        await tx.CommitAsync(ct);
        return result;
    }

    private Task<PlanTemplate?> Source(Patient patient, CancellationToken ct) =>
        db.Set<PlanTemplate>().AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == patient.SelectedTemplateId && x.Status == "Published", ct);

    public async Task<PlanEditor> Editor(Guid id, CancellationToken ct)
    {
        var patient = await Resolve(id, ct);
        var plan = await Approved(patient.Id, ct);
        if (plan == null)
        {
            var template = await Source(patient, ct);
            if (template == null) return new([], new(0, null, null, null, null), null, null);
            TemplatePreview preview;
            try { preview = await templates.Get(template.Code, ct); }
            catch (TemplateError) { throw new PlanError(409, "template_changed"); }
            var slots = preview.Slots.Select((s, i) => new PlanSlot(s.Title, s.Time, s.Kcal,
                s.Options.Select(o => new PlanAlternative(o.Text, o.GramsLabel, PublicImage(o.Image),
                    o.Ingredients.Select(x => new PlanPart(x.FoodId, x.Grams)).ToArray())).ToArray(),
                s.Sides, PublicImage(s.Image), $"slot-{i + 1}")).ToArray();
            return new(slots, new(preview.TotalKcal, template.Protein, template.Carbs, template.Fat, template.WaterCups), null, null);
        }
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var planId = plan.Id;
        plan = await db.Set<NutritionPlan>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == planId && x.PatientId == patient.Id && x.ApprovedAt != null, ct)
            ?? throw Missing();
        var state = await Load(plan, ct);
        var day = (await Days(state.Current.Id, state.View.Day, ct)).Single();
        await tx.CommitAsync(ct);
        return new(day.Slots, state.View.Targets, Convert.ToBase64String(plan.Version), state.View);
    }

    public async Task<RevisionView[]> History(Guid id, CancellationToken ct)
    {
        var patient = await Resolve(id, ct);
        var plans = db.Set<NutritionPlan>().Where(p => p.PatientId == patient.Id);
        var rows = await db.Set<PlanVersion>().AsNoTracking().Where(v => plans.Any(p => p.Id == v.NutritionPlanId))
            .OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Revision).ToArrayAsync(ct);
        return rows.Select(x => new RevisionView(x.Revision, x.CreatedAt,
            JsonSerializer.Deserialize<PlanSnapshot>(x.SnapshotJson)!)).ToArray();
    }

    private async Task<NutritionPlan> Start(Patient patient, DateTimeOffset now, CancellationToken ct)
    {
        var def = await db.Set<ProgramDefinition>().SingleOrDefaultAsync(d => d.IsDefault && d.DurationMonths == 4, ct)
            ?? throw new PlanError(409, "program_not_configured");
        var source = await Source(patient, ct);
        var start = await Today(ct);
        var plan = new NutritionPlan { TenantId = TenantId, PatientId = patient.Id, ProgramDefinitionId = def.Id,
            TemplateId = source?.Id, Protein = source?.Protein, Carbs = source?.Carbs, Fat = source?.Fat,
            WaterCups = source?.WaterCups, Status = "Approved", ApprovedAt = now, ApprovedById = Actor.UserId,
            StartDate = start, CreatedAt = now };
        db.Add(plan);
        var length = def.DaysPerBlock!.Value;
        for (int n = 1; n <= def.BlockCount; n++)
        {
            var block = new PlanBlock { TenantId = TenantId, PatientId = patient.Id, NutritionPlanId = plan.Id,
                BlockNumber = n, StartDay = (n - 1) * length + 1, EndDay = n * length };
            if (n == 1)
            {
                block.StartDate = start;
                block.EndDate = start.AddDays(length - 1);
                block.UnlockedAt = now;
                block.UnlockedByUserId = Actor.UserId;
            }
            db.Add(block);
            for (int d = block.StartDay; d <= block.EndDay; d++)
                db.Add(new PlanDay { TenantId = TenantId, BlockId = block.Id, DayNumber = d,
                    ScheduledDate = block.StartDate?.AddDays(d - block.StartDay) });
        }
        return plan;
    }

    public async Task<PlanEditor> Save(Guid id, PlanSave input, CancellationToken ct)
    {
        var kcal = PlanRules.Validate(input.Slots);
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var patient = await Resolve(id, ct);
            ValidateImages(id, input.Slots);
            var now = clock.GetUtcNow();
            var existing = await Approved(id, ct);
            if (existing == null ? input.Version != null : input.Version != Convert.ToBase64String(existing.Version))
                throw new PlanError(409, "plan_changed");
            var plan = existing ?? await Start(patient, now, ct);
            plan.Calories = kcal;
            if (existing != null) db.Entry(plan).Property(x => x.Calories).IsModified = true;
            await db.SaveChangesAsync(ct);
            var state = await Load(plan, ct);
            if (state.Current.EndDate < await Today(ct)) throw new PlanError(409, "block_ended");
            var foods = await ReplaceMeals(state, input.Slots, ct);
            var revision = await db.Set<PlanVersion>().Where(v => v.NutritionPlanId == plan.Id)
                .MaxAsync(v => (int?)v.Revision, ct) ?? 0;
            var snapshot = new PlanSnapshot(state.View.Day, state.Current.EndDay, state.View.Targets, input.Slots, foods);
            db.Add(new PlanVersion { TenantId = TenantId, NutritionPlanId = plan.Id, Revision = revision + 1,
                SnapshotJson = JsonSerializer.Serialize(snapshot), CreatedById = Actor.UserId, CreatedAt = now });
            db.Add(new AuditLog { TenantId = TenantId, ActorId = Actor.UserId, EntityType = "NutritionPlan",
                EntityId = plan.Id, Action = existing == null ? "plan.approve" : "plan.edit", OccurredAt = now });
            await db.SaveChangesAsync(ct);
            var slots = (await Days(state.Current.Id, state.View.Day, ct)).Single().Slots;
            await tx.CommitAsync(ct);
            return new(slots, state.View.Targets, Convert.ToBase64String(plan.Version), state.View);
        }
        catch (DbUpdateConcurrencyException) { throw new PlanError(409, "plan_changed"); }
        catch (Exception ex) when (ex.GetBaseException() is SqlException { Number: 1205 or 2601 or 2627 })
        { throw new PlanError(409, "plan_changed"); }
    }
}
