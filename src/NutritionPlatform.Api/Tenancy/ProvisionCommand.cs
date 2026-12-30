using System.Text.Json;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Tenancy;

namespace NutritionPlatform.Api.Tenancy;

internal static class ProvisionCommand
{
    private sealed record Input(Tenant Clinic, Guid OwnerUserId, string Username);

    public static async Task<int> RunAsync()
    {
        var connection = Environment.GetEnvironmentVariable("NUTRITION_PROVISION_SQL");
        if (string.IsNullOrWhiteSpace(connection) || !Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Supply operator SQL configuration and JSON via stdin.");
            return 2;
        }
        try
        {
            var input = await JsonSerializer.DeserializeAsync<Input>(Console.OpenStandardInput(), JsonSerializerOptions.Web);
            if (input?.Clinic == null) throw new ArgumentException();
            var id = await TenantProvisioning.CreateAsync(connection, input.Clinic, input.OwnerUserId, input.Username);
            Console.WriteLine(id);
            return 0;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Provisioning failed. Check input, duplicate slug, schema and operator access.");
            return 1;
        }
    }
}
