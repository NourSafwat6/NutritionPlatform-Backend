using NutritionPlatform.Application.Abstractions;

namespace NutritionPlatform.UnitTests;

public class TenantContextTests
{
    private sealed record Context(Guid? TenantId) : ITenantContext;

    [Fact]
    public void MissingOrEmptyTenantFailsClosed()
    {
        Assert.Throws<InvalidOperationException>(() => new Context(null).RequireTenantId());
        Assert.Throws<InvalidOperationException>(() => new Context(Guid.Empty).RequireTenantId());
    }

    [Fact]
    public void TrustedContextReturnsItsOwnId()
    {
        var id = Guid.NewGuid();
        Assert.Equal(id, new Context(id).RequireTenantId());
    }
}
