using System.Text.Json.Serialization;

namespace NutritionPlatform.Application.Foods;

public sealed record CategoryItem(string Id, string Label);
public sealed record FoodInput(string Id, string Name, string Category,
    [property: JsonRequired] decimal Kcal, [property: JsonRequired] decimal Protein,
    [property: JsonRequired] decimal Carbs, [property: JsonRequired] decimal Fat,
    string? ImageUrl = null, string? Version = null);
public sealed record FoodImport(CategoryItem[] Categories, FoodInput[] Foods);
public sealed record ImportResult(int CategoriesAdded, int FoodsAdded);
public sealed record PortionRequest(string Id, decimal Grams);
public sealed record Nutrients(decimal Kcal, decimal Protein, decimal Carbs, decimal Fat);
public sealed record Portion(string Id, decimal Grams, Nutrients Exact, Nutrients Display);
public sealed class FoodError(int status, string error) : Exception(error)
{
    public int Status { get; } = status;
}

public static class FoodRules
{
    public static bool ValidId(string? code, int limit = 100) =>
        !string.IsNullOrWhiteSpace(code) && code.Length <= limit &&
        code.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static bool Fits(decimal value) =>
        value is >= 0 and <= 9999999.999m && decimal.Round(value, 3) == value;

    public static void Validate(FoodInput? food)
    {
        if (food == null || !ValidId(food.Id) || food.Id.Equals("categories", StringComparison.OrdinalIgnoreCase) ||
            !ValidId(food.Category, 64) ||
            string.IsNullOrWhiteSpace(food.Name) || food.Name.Length > 200 ||
            !Fits(food.Kcal) || !Fits(food.Protein) || !Fits(food.Carbs) || !Fits(food.Fat))
            throw new FoodError(400, "invalid_food");
        if (food.ImageUrl is string image && (image.Length > 2048 ||
            !Uri.TryCreate(image, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0)) throw new FoodError(400, "invalid_image");
    }

    public static Portion Calculate(FoodInput food, decimal grams)
    {
        if (grams <= 0 || !Fits(grams)) throw new FoodError(400, "invalid_grams");
        decimal Scale(decimal value) => value * grams / 100m;
        static decimal Display(decimal value) => decimal.Round(value, 0, MidpointRounding.AwayFromZero);
        var exact = new Nutrients(Scale(food.Kcal), Scale(food.Protein), Scale(food.Carbs), Scale(food.Fat));
        return new(food.Id, grams, exact, new Nutrients(Display(exact.Kcal), Display(exact.Protein),
            Display(exact.Carbs), Display(exact.Fat)));
    }
}

public interface IFoodLibrary
{
    Task<CategoryItem[]> Categories(CancellationToken ct);
    Task<FoodInput[]> Search(string? q, string? category, Guid? forPatientId, CancellationToken ct);
    Task<FoodInput> Get(string id, CancellationToken ct);
    Task<FoodInput> Create(FoodInput input, CancellationToken ct);
    Task<FoodInput> Update(string id, FoodInput input, CancellationToken ct);
    Task<ImportResult> Import(FoodImport input, CancellationToken ct);
}
