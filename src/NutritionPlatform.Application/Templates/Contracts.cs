namespace NutritionPlatform.Application.Templates;

public sealed record IngredientInput(string FoodId, decimal Grams);
public sealed record TemplateChoice(string Text, string GramsLabel, IngredientInput[] Ingredients, string? Image = null);
public sealed record TemplateSlot(string Title, string Time, decimal Kcal, string? Sides, TemplateChoice[] Options, string? Image = null);
public sealed record TemplateInput(string Name, decimal Kcal, string? Note, string? Goal, TemplateSlot[] Slots);
public sealed record TemplateCard(string Id, string Name, decimal Kcal, string? Note, string? Goal,
    bool Active, int? Patients, string? Version);
public sealed record TemplatePreview(TemplateCard Card, TemplateSlot[] Slots, decimal TotalKcal);
public sealed record TemplateVersion(string Version);
public enum TemplateAction { Clone, Publish, Unpublish, Archive }
public sealed class TemplateError(int status, string message) : Exception(message)
{
    public int Status => status;
}

public interface ITemplates
{
    Task<TemplateCard[]> List(CancellationToken ct);
    Task<TemplateCard?> Suggest(string goal, CancellationToken ct);
    Task<TemplatePreview> Get(string id, CancellationToken ct);
    Task<TemplateCard> Save(string? id, string? version, TemplateInput input, CancellationToken ct);
    Task<TemplateCard> Change(string id, string version, TemplateAction action, CancellationToken ct);
}

public static class TemplateRules
{
    public static TemplateCard? Suggest(IEnumerable<TemplateCard> cards, string goal)
    {
        var available = cards.Where(x => x.Active).OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
        if (goal == "زيادة وزن") return available.MaxBy(x => x.Kcal);
        var code = goal switch { "إنقاص وزن" => "cut", "تثبيت وزن" => "hold", _ => "b1" };
        return available.FirstOrDefault(x => x.Goal == goal) ?? available.FirstOrDefault(x => x.Id == code);
    }

    private static bool Amount(decimal value) => value is >= 0 and < 10000000 && decimal.Round(value, 3) == value;
    private static bool Missing(string? value, int max) => string.IsNullOrWhiteSpace(value) || value.Length > max;

    public static void Validate(TemplateInput input)
    {
        if (Missing(input.Name, 200) || !Amount(input.Kcal) || input.Goal?.Length > 100 ||
            input.Slots is null || input.Slots.Any(s => s is null || Missing(s.Title, 200) || Missing(s.Time, 64)
                || !Amount(s.Kcal) || s.Image?.Length > 2048 || s.Options is null ||
                s.Options.Any(o => o is null || Missing(o.Text, int.MaxValue) || o.GramsLabel is null ||
                    o.GramsLabel.Length > 256 || o.Image?.Length > 2048 || o.Ingredients is null ||
                    o.Ingredients.Any(i => i is null || Missing(i.FoodId, 100) || i.Grams <= 0 || !Amount(i.Grams)))))
            throw new TemplateError(400, "invalid_template");
    }

    public static void RequireMeals(TemplateSlot[] slots)
    {
        if (slots.Length == 0 || slots.Any(s => s.Options.Length == 0))
            throw new TemplateError(400, "incomplete_template");
    }
}
