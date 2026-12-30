using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Application.Templates;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.Infrastructure.Templates;

internal sealed class TemplateLibrary(AppDbContext db, TenantContext scope, TimeProvider clock) : ITemplates
{
    private TenantMembership Actor => scope.Member ?? throw new TemplateError(403, "forbidden");
    private bool Owner => Actor.Role == MemberRole.Doctor && Actor.IsTenantOwner;
    private IQueryable<PlanTemplate> Visible()
    {
        var all = db.Set<PlanTemplate>().Where(t => t.Status != "Archived");
        return Owner ? all : all.Where(t => t.Status == "Published");
    }

    private TemplateCard Card(PlanTemplate t, int count) =>
        new(t.Code, t.Name, t.Calories ?? 0, t.Notes, t.Goal, t.Status == "Published",
            Actor.Role == MemberRole.Doctor ? count : null, Owner ? Convert.ToBase64String(t.Version) : null);

    private IQueryable<Patient> Patients()
    {
        var doctor = Actor.UserId;
        return db.Set<Patient>().Where(p => p.AssignedDoctorId == doctor);
    }

    public async Task<TemplateCard[]> List(CancellationToken ct)
    {
        var items = await Visible().AsNoTracking().OrderBy(t => t.CreatedAt).ThenBy(t => t.Code).ToArrayAsync(ct);
        if (Actor.Role == MemberRole.Secretary) return items.Select(t => Card(t, 0)).ToArray();
        var counts = await Patients().Where(p => p.SelectedTemplateId != null)
            .GroupBy(p => p.SelectedTemplateId!.Value).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return items.Select(t => Card(t, counts.GetValueOrDefault(t.Id))).ToArray();
    }

    public async Task<TemplateCard?> Suggest(string goal, CancellationToken ct) =>
        TemplateRules.Suggest(await List(ct), goal.Trim());

    private async Task<PlanTemplate> Find(string code, CancellationToken ct) =>
        await Visible().SingleOrDefaultAsync(t => t.Code == code, ct)
            ?? throw new TemplateError(404, "template_not_found");

    private async Task<TemplateSlot[]> Meals(Guid id, CancellationToken ct)
    {
        var meals = db.Set<TemplateMeal>().Where(m => m.TemplateId == id);
        var choices = db.Set<TemplateMealOption>().Where(o => meals.Any(m => m.Id == o.TemplateMealId));
        var ingredients = from i in db.Set<TemplateIngredient>()
                          join f in db.Set<Food>() on i.FoodId equals f.Id
                          where choices.Any(o => o.Id == i.TemplateOptionId)
                          orderby f.Code
                          select new { i.TemplateOptionId, f.Code, i.Grams };
        var parts = (await ingredients.ToArrayAsync(ct)).ToLookup(i => i.TemplateOptionId,
            i => new IngredientInput(i.Code, i.Grams));
        var options = (await choices.AsNoTracking().OrderBy(o => o.Position).ToArrayAsync(ct))
            .ToLookup(o => o.TemplateMealId, o => new TemplateChoice(o.Text, o.GramsLabel, parts[o.Id].ToArray(), o.ImageUrl));
        return (await meals.AsNoTracking().OrderBy(m => m.Position).ToArrayAsync(ct))
            .Select(m => new TemplateSlot(m.Title, m.TimeLabel, m.Calories ?? 0, m.Sides, options[m.Id].ToArray(), m.ImageUrl))
            .ToArray();
    }

    public async Task<TemplatePreview> Get(string id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var t = await Find(id, ct);
        var slots = await Meals(t.Id, ct);
        var card = Card(t, await Patients().CountAsync(p => p.SelectedTemplateId == t.Id, ct));
        await tx.CommitAsync(ct);
        return new(card, slots, slots.Sum(s => s.Kcal));
    }

    private async Task ClearMeals(Guid id, CancellationToken ct)
    {
        var meals = db.Set<TemplateMeal>().Where(m => m.TemplateId == id);
        var options = db.Set<TemplateMealOption>().Where(o => meals.Any(m => m.Id == o.TemplateMealId));
        db.RemoveRange(await db.Set<TemplateIngredient>()
            .Where(i => options.Any(o => o.Id == i.TemplateOptionId)).ToArrayAsync(ct));
        db.RemoveRange(await options.ToArrayAsync(ct));
        db.RemoveRange(await meals.ToArrayAsync(ct));
        await db.SaveChangesAsync(ct);
    }

    private async Task AddMeals(Guid id, TemplateSlot[] slots, CancellationToken ct)
    {
        var tenant = db.CurrentTenantId;
        var codes = slots.SelectMany(s => s.Options).SelectMany(o => o.Ingredients)
            .Select(i => i.FoodId).Distinct().ToArray();
        var foods = await db.Set<Food>().Where(f => codes.Contains(f.Code)).ToDictionaryAsync(f => f.Code, f => f.Id, ct);
        if (codes.Any(c => !foods.ContainsKey(c))) throw new TemplateError(400, "unknown_food");
        int position = 0;
        foreach (var slot in slots)
        {
            var meal = new TemplateMeal { TenantId = tenant, TemplateId = id, Position = ++position,
                Title = slot.Title, TimeLabel = slot.Time, Calories = slot.Kcal, Sides = slot.Sides, ImageUrl = slot.Image };
            db.Add(meal);
            int order = 0;
            foreach (var choice in slot.Options)
            {
                var option = new TemplateMealOption { TenantId = tenant, TemplateMealId = meal.Id, Position = ++order,
                    Text = choice.Text, GramsLabel = choice.GramsLabel, ImageUrl = choice.Image, IsVerified = false };
                db.Add(option);
                foreach (var part in choice.Ingredients)
                    db.Add(new TemplateIngredient { TenantId = tenant, TemplateOptionId = option.Id,
                        FoodId = foods[part.FoodId], Grams = part.Grams });
            }
        }
    }

    private PlanTemplate Draft(string name)
    {
        var t = new PlanTemplate { TenantId = db.CurrentTenantId, CreatedById = Actor.UserId,
            Code = Guid.NewGuid().ToString("N"), Name = name, Status = "Draft", CreatedAt = clock.GetUtcNow() };
        db.Add(t);
        return t;
    }

    private async Task<PlanTemplate> Check(string id, string? version, CancellationToken ct)
    {
        var t = await Find(id, ct);
        if (Convert.ToBase64String(t.Version) != version) throw new TemplateError(409, "template_changed");
        return t;
    }

    private async Task Persist(PlanTemplate t, string action, CancellationToken ct)
    {
        t.UpdatedAt = clock.GetUtcNow();
        if (db.Entry(t).State != EntityState.Added) db.Entry(t).Property(x => x.UpdatedAt).IsModified = true;
        db.Add(new AuditLog { TenantId = db.CurrentTenantId, ActorId = Actor.UserId, EntityType = "PlanTemplate",
            EntityId = t.Id, Action = action, OccurredAt = clock.GetUtcNow() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new TemplateError(409, "template_changed"); }
    }

    public async Task<TemplateCard> Save(string? id, string? version, TemplateInput input, CancellationToken ct)
    {
        if (!Owner) throw new TemplateError(403, "owner_required");
        TemplateRules.Validate(input);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = id == null ? Draft(input.Name) : await Check(id, version, ct);
        if (t.Status == "Published") TemplateRules.RequireMeals(input.Slots);
        t.Name = input.Name.Trim();
        t.Goal = input.Goal?.Trim();
        t.Notes = input.Note;
        t.Calories = input.Kcal;
        await Persist(t, id == null ? "template.create" : "template.edit", ct);
        if (id != null) await ClearMeals(t.Id, ct);
        await AddMeals(t.Id, input.Slots, ct);
        await db.SaveChangesAsync(ct);
        var result = Card(t, await Patients().CountAsync(p => p.SelectedTemplateId == t.Id, ct));
        await tx.CommitAsync(ct);
        return result;
    }

    public async Task<TemplateCard> Change(string id, string version, TemplateAction action, CancellationToken ct)
    {
        if (!Owner) throw new TemplateError(403, "owner_required");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var t = await Check(id, version, ct);
        switch (action)
        {
            case TemplateAction.Clone:
                var slots = await Meals(t.Id, ct);
                var copy = Draft(t.Name);
                copy.Notes = t.Notes;
                copy.Goal = t.Goal;
                copy.Calories = t.Calories;
                copy.Protein = t.Protein;
                copy.Carbs = t.Carbs;
                copy.Fat = t.Fat;
                copy.WaterCups = t.WaterCups;
                await AddMeals(copy.Id, slots, ct);
                if (!await Visible().AnyAsync(x => x.Id == t.Id && x.Version == t.Version, ct))
                    throw new TemplateError(409, "template_changed");
                t = copy;
                break;
            case TemplateAction.Publish:
                TemplateRules.RequireMeals(await Meals(t.Id, ct));
                t.Status = "Published";
                break;
            case TemplateAction.Unpublish:
                t.Status = "Draft";
                break;
            case TemplateAction.Archive:
                t.Status = "Archived";
                break;
        }
        await Persist(t, "template." + action, ct);
        var result = Card(t, await Patients().CountAsync(p => p.SelectedTemplateId == t.Id, ct));
        await tx.CommitAsync(ct);
        return result;
    }
}
