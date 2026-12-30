namespace NutritionPlatform.Domain.Common;

public interface ITenantOwned
{
    Guid TenantId { get; }
}
