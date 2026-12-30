using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Application.Foods;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.Infrastructure.Foods;

internal sealed class FoodLibrary(AppDbContext db, TenantContext scope, TimeProvider clock) : IFoodLibrary
{
    private TenantMembership Actor => scope.Member ?? throw new FoodError(403, "forbidden");
    private void OwnerOnly()
    {
        if (Actor.Role != MemberRole.Doctor || !Actor.IsTenantOwner)
            throw new FoodError(403, "owner_required");
    }

    private sealed record Entry(Food Item, string Category);
    private static FoodInput View(Food f, string category) =>
        new(f.Code, f.Name, category, f.CaloriesPer100g, f.ProteinPer100g, f.CarbsPer100g,
            f.FatPer100g, f.ImageUrl, Convert.ToBase64String(f.Version));

    public Task<CategoryItem[]> Categories(CancellationToken ct) =>
        db.Set<FoodCategory>().AsNoTracking().OrderBy(c => c.Name).ThenBy(c => c.Code)
            .Select(c => new CategoryItem(c.Code, c.Name)).ToArrayAsync(ct);

    private async Task<IQueryable<Food>> Candidates(Guid patientId, CancellationToken ct)
    {
        if (Actor.Role != MemberRole.Doctor) throw new FoodError(403, "forbidden");
        var doctor = Actor.UserId;
        var patient = await db.Set<Patient>().Where(p => p.Id == patientId && p.AssignedDoctorId == doctor)
            .Select(p => new { p.AllergyDetails }).SingleOrDefaultAsync(ct)
            ?? throw new FoodError(404, "patient_not_found");
        // Until approved allergen mapping exists, never infer safety from free text.
        var allergies = from link in db.Set<PatientCondition>()
                        join condition in db.Set<HealthCondition>() on link.ConditionId equals condition.Id
                        where link.PatientId == patientId && condition.Code == "allergy"
                        select link.Id;
        if (!string.IsNullOrWhiteSpace(patient.AllergyDetails) || await allergies.AnyAsync(ct))
            throw new FoodError(409, "allergy_review_required");
        return db.Set<Food>().Where(f => db.Set<PatientFoodPreference>()
            .Any(link => link.PatientId == patientId && link.FoodId == f.Id));
    }

    public async Task<FoodInput[]> Search(string? q, string? category, Guid? forPatientId, CancellationToken ct)
    {
        var foods = forPatientId is Guid id ? await Candidates(id, ct) : db.Set<Food>().AsQueryable();
        var term = q?.Trim();
        if (!string.IsNullOrEmpty(term)) foods = foods.Where(f => f.Name.Contains(term));
        var categories = db.Set<FoodCategory>().AsQueryable();
        if (!string.IsNullOrEmpty(category) && category != "all")
            categories = categories.Where(c => c.Code == category);
        var rows = await (from food in foods.AsNoTracking()
                          join c in categories on food.CategoryId equals c.Id
                          orderby food.Name, food.Code
                          select new Entry(food, c.Code)).ToListAsync(ct);
        return rows.Select(r => View(r.Item, r.Category)).ToArray();
    }

    public async Task<FoodInput> Get(string id, CancellationToken ct)
    {
        var row = await (from f in db.Set<Food>().AsNoTracking()
                         join c in db.Set<FoodCategory>() on f.CategoryId equals c.Id
                         where f.Code == id select new Entry(f, c.Code)).SingleOrDefaultAsync(ct)
                         ?? throw new FoodError(404, "food_not_found");
        return View(row.Item, row.Category);
    }

    private Food Add(FoodInput input, FoodCategory category)
    {
        var food = new Food
        {
            TenantId = db.CurrentTenantId, CategoryId = category.Id, Code = input.Id, Name = input.Name.Trim(),
            CaloriesPer100g = input.Kcal, ProteinPer100g = input.Protein, CarbsPer100g = input.Carbs,
            FatPer100g = input.Fat, ImageUrl = input.ImageUrl, CreatedByUserId = Actor.UserId,
            CreatedAt = clock.GetUtcNow()
        };
        db.Add(food);
        return food;
    }

    private async Task<FoodCategory> Category(string code, CancellationToken ct) =>
        await db.Set<FoodCategory>().SingleOrDefaultAsync(c => c.Code == code, ct)
            ?? throw new FoodError(400, "unknown_category");

    private async Task Save(string action, Guid? id, CancellationToken ct)
    {
        db.Add(new AuditLog { TenantId = db.CurrentTenantId, ActorId = Actor.UserId,
            EntityType = "Food", EntityId = id, Action = action, OccurredAt = clock.GetUtcNow() });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new FoodError(409, "food_changed"); }
        catch (DbUpdateException e) when (e.InnerException is SqlException { Number: 2601 or 2627 })
        { throw new FoodError(409, "duplicate_code"); }
    }

    public async Task<FoodInput> Create(FoodInput input, CancellationToken ct)
    {
        OwnerOnly();
        FoodRules.Validate(input);
        var category = await Category(input.Category, ct);
        var food = Add(input, category);
        await Save("Food.Created", food.Id, ct);
        return View(food, category.Code);
    }

    public async Task<FoodInput> Update(string id, FoodInput input, CancellationToken ct)
    {
        OwnerOnly();
        FoodRules.Validate(input);
        var food = await db.Set<Food>().SingleOrDefaultAsync(f => f.Code == id, ct)
            ?? throw new FoodError(404, "food_not_found");
        if (food.Code != input.Id) throw new FoodError(400, "immutable_food_id");
        if (input.Version != Convert.ToBase64String(food.Version)) throw new FoodError(409, "food_changed");
        var category = await Category(input.Category, ct);
        food.Name = input.Name.Trim();
        food.CategoryId = category.Id;
        food.CaloriesPer100g = input.Kcal;
        food.ProteinPer100g = input.Protein;
        food.CarbsPer100g = input.Carbs;
        food.FatPer100g = input.Fat;
        food.ImageUrl = input.ImageUrl;
        food.UpdatedAt = clock.GetUtcNow();
        await Save("Food.Updated", food.Id, ct);
        return View(food, category.Code);
    }

    public async Task<ImportResult> Import(FoodImport input, CancellationToken ct)
    {
        OwnerOnly();
        if (input.Categories == null || input.Foods == null ||
            (input.Categories.Length == 0 && input.Foods.Length == 0))
            throw new FoodError(400, "empty_import");
        var categories = (await db.Set<FoodCategory>().ToListAsync(ct))
            .ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);
        var incoming = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in input.Categories)
        {
            if (c == null || !FoodRules.ValidId(c.Id, 64) || c.Id.Equals("all", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(c.Label) || c.Label.Length > 150)
                throw new FoodError(400, "invalid_category");
            if (!incoming.Add(c.Id)) throw new FoodError(409, "duplicate_code");
            if (categories.TryGetValue(c.Id, out var prior))
            {
                if (prior.Name != c.Label.Trim()) throw new FoodError(409, "category_conflict");
                continue;
            }
            var category = new FoodCategory { TenantId = db.CurrentTenantId, Code = c.Id, Name = c.Label.Trim() };
            categories.Add(c.Id, category);
            db.Add(category);
        }
        var codes = new HashSet<string>(await db.Set<Food>().Select(f => f.Code).ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);
        foreach (var food in input.Foods)
        {
            FoodRules.Validate(food);
            if (!codes.Add(food.Id)) throw new FoodError(409, "duplicate_code");
            if (!categories.TryGetValue(food.Category, out var category))
                throw new FoodError(400, "unknown_category");
            Add(food, category);
        }
        var added = db.ChangeTracker.Entries<FoodCategory>().Count(e => e.State == EntityState.Added);
        await Save("Food.Imported", null, ct);
        return new(added, input.Foods.Length);
    }
}
