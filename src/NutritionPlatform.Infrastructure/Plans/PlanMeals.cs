using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Plans;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Plans;

namespace NutritionPlatform.Infrastructure.Plans;

internal sealed partial class PlanService
{
    private async Task<DayView[]> Days(Guid blockId, int? number, CancellationToken ct)
    {
        var days = await db.Set<PlanDay>().AsNoTracking().Where(d => d.BlockId == blockId &&
            (number == null || d.DayNumber == number)).OrderBy(d => d.DayNumber).ToArrayAsync(ct);
        var ids = days.Select(d => d.Id).ToArray();
        var meals = db.Set<PlanMeal>().Where(m => ids.Contains(m.PlanDayId));
        var options = db.Set<MealOption>().Where(o => meals.Any(m => m.Id == o.MealId));
        var parts = await (from i in db.Set<MealIngredient>()
                           join f in db.Set<Food>() on i.FoodId equals f.Id
                           where options.Any(o => o.Id == i.OptionId)
                           orderby f.Code
                           select new { i.OptionId, f.Code, i.Grams }).ToArrayAsync(ct);
        var components = parts.ToLookup(i => i.OptionId, i => new PlanPart(i.Code, i.Grams));
        var choices = (await options.AsNoTracking().OrderBy(o => o.Position).ToArrayAsync(ct))
            .ToLookup(o => o.MealId, o => new PlanAlternative(o.Text, o.GramsLabel, o.ImageUrl, components[o.Id].ToArray()));
        var slots = (await meals.AsNoTracking().OrderBy(m => m.Position).ToArrayAsync(ct))
            .ToLookup(m => m.PlanDayId, m => new PlanSlot(m.Title, m.TimeLabel, m.Calories ?? 0,
                choices[m.Id].ToArray(), m.Sides, m.ImageUrl, m.Id.ToString("N")));
        return days.Select(d => new DayView(d.DayNumber, d.ScheduledDate, d.ImageUrl, slots[d.Id].ToArray())).ToArray();
    }

    private async Task<FoodSnapshot[]> ReplaceMeals(State state, PlanSlot[] slots, CancellationToken ct)
    {
        var codes = slots.SelectMany(s => s.Options).SelectMany(o => o.Ingredients ?? [])
            .Select(x => x.FoodId).Distinct().ToArray();
        var foods = await db.Set<Food>().AsNoTracking().Where(x => codes.Contains(x.Code)).ToDictionaryAsync(x => x.Code, ct);
        if (codes.Any(c => !foods.ContainsKey(c))) throw new PlanError(400, "unknown_food");
        var ids = await db.Set<PlanDay>().Where(d => d.BlockId == state.Current.Id && d.DayNumber >= state.View.Day)
            .Select(d => d.Id).ToArrayAsync(ct);
        var meals = db.Set<PlanMeal>().Where(m => ids.Contains(m.PlanDayId));
        var options = db.Set<MealOption>().Where(o => meals.Any(m => m.Id == o.MealId));
        if (await db.Set<PatientMealChoice>().AnyAsync(c => meals.Any(m => m.Id == c.MealId), ct))
            throw new PlanError(409, "meal_choice_exists");
        db.RemoveRange(await db.Set<MealIngredient>().Where(i => options.Any(o => o.Id == i.OptionId)).ToArrayAsync(ct));
        db.RemoveRange(await options.ToArrayAsync(ct));
        db.RemoveRange(await meals.ToArrayAsync(ct));
        await db.SaveChangesAsync(ct);

        foreach (var day in ids)
        {
            int position = 0;
            foreach (var slot in slots)
            {
                var meal = new PlanMeal { TenantId = TenantId, PlanDayId = day, Position = ++position,
                    Title = slot.Title, TimeLabel = slot.Time, Calories = slot.Kcal, Sides = slot.Sides, ImageUrl = slot.Image };
                db.Add(meal);
                int index = 0;
                foreach (var item in slot.Options)
                {
                    var option = new MealOption { TenantId = TenantId, MealId = meal.Id, Position = ++index,
                        Text = item.Text, GramsLabel = item.Grams, ImageUrl = item.Image, IsVerified = false };
                    db.Add(option);
                    foreach (var part in item.Ingredients ?? [])
                    {
                        var f = foods[part.FoodId];
                        db.Add(new MealIngredient { TenantId = TenantId, OptionId = option.Id, FoodId = f.Id,
                            Grams = part.Grams, FoodName = f.Name, CaloriesPer100g = f.CaloriesPer100g,
                            ProteinPer100g = f.ProteinPer100g, CarbsPer100g = f.CarbsPer100g, FatPer100g = f.FatPer100g });
                    }
                }
            }
        }
        return foods.Values.Select(f => new FoodSnapshot(f.Code, f.Name, f.CaloriesPer100g, f.ProteinPer100g,
            f.CarbsPer100g, f.FatPer100g)).ToArray();
    }
}
