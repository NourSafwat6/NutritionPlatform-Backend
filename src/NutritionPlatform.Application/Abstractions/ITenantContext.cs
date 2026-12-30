namespace NutritionPlatform.Application.Abstractions;

public interface ITenantContext
{
    Guid? TenantId { get; }
}

public static class TenantContextExtensions
{
    public static Guid RequireTenantId(this ITenantContext context) =>
        context.TenantId is Guid id && id != Guid.Empty
            ? id
            : throw new InvalidOperationException("A trusted tenant is required.");
}
