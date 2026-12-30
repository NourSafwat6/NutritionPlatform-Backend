namespace NutritionPlatform.Application.Plans;

public sealed record PlanPart(string FoodId, decimal Grams);
public sealed record PlanAlternative(string Text, string Grams, string? Image = null, PlanPart[]? Ingredients = null);
public sealed record PlanSlot(string Title, string Time, decimal Kcal, PlanAlternative[] Options,
    string? Sides = null, string? Image = null, string? Id = null);
public sealed record PlanSave(PlanSlot[] Slots, string? Version = null);
public sealed record PlanTargets(decimal Kcal, decimal? Protein, decimal? Carbs, decimal? Fat, int? Water);
public sealed record ProgramView(int Day, int Block, int TotalDays, int Blocks, int DaysPerBlock,
    int UnlockedBlocks, DateOnly StartDate, bool WaitingForFollowUp, PlanTargets Targets);
public sealed record PlanEditor(PlanSlot[] Slots, PlanTargets Targets, string? Version, ProgramView? Program);
public sealed record DayView(int Day, DateOnly? Date, string? Image, PlanSlot[] Slots);
public sealed record BlockView(int Block, int StartDay, int EndDay, bool Locked, DayView[] Days);
public sealed record FoodSnapshot(string FoodId, string Name, decimal Kcal, decimal Protein, decimal Carbs, decimal Fat);
public sealed record PlanSnapshot(int FromDay, int ToDay, PlanTargets Targets, PlanSlot[] Slots, FoodSnapshot[] Foods);
public sealed record RevisionView(int Revision, DateTimeOffset CreatedAt, PlanSnapshot Snapshot);
public sealed record PlanImage(string Image);
public sealed record ImageData(byte[] Bytes, string Type);
public sealed class PlanError(int status, string message) : Exception(message)
{
    public int Status => status;
}

public interface IPlans
{
    Task<PlanEditor> Editor(Guid id, CancellationToken ct);
    Task<PlanEditor> Save(Guid id, PlanSave input, CancellationToken ct);
    Task<RevisionView[]> History(Guid id, CancellationToken ct);
    Task<ProgramView> Summary(CancellationToken ct);
    Task<BlockView> Block(Guid? id, int block, CancellationToken ct);
    Task<DayView> Day(int? day, CancellationToken ct);
    Task<PlanImage> Upload(Guid id, byte[] bytes, CancellationToken ct);
    Task<ImageData> Image(Guid id, Guid key, CancellationToken ct);
}

public static class PlanRules
{
    public static int CurrentDay(int first, int last, DateOnly start, DateOnly today) =>
        Math.Clamp(first + today.DayNumber - start.DayNumber, first, last);

    private static bool Missing(string? text, int max) => string.IsNullOrWhiteSpace(text) || text.Length > max;
    private static bool Invalid(decimal n) => n < 0 || n >= 10000000 || decimal.Round(n, 3) != n;
    public static decimal Validate(PlanSlot[] slots)
    {
        if (slots is not { Length: > 0 } || slots.Any(s => s is null || Missing(s.Title, 200) ||
            Missing(s.Time, 64) || Invalid(s.Kcal) || s.Options is not { Length: > 0 } ||
            s.Options.Any(o => o is null || Missing(o.Text, int.MaxValue) || Missing(o.Grams, 256) ||
                o.Ingredients?.Any(i => i is null || Missing(i.FoodId, 100) || i.Grams <= 0 || Invalid(i.Grams)) == true)))
            throw new PlanError(400, "invalid_meals");
        var kcal = slots.Sum(x => x.Kcal);
        if (kcal == 0 || Invalid(kcal)) throw new PlanError(400, "invalid_total");
        return kcal;
    }
}
