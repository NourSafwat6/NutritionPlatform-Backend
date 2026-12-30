using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Patients;

namespace NutritionPlatform.Api.Authentication;

internal sealed class CodeVault(IDataProtectionProvider provider, IConfiguration config) : ICodeVault
{
    private IDataProtector Protector(ActivationCode row) =>
        provider.CreateProtector("Reception.Code.v1", row.TenantId.ToString("N"),
            row.PatientId.ToString("N"), row.Id.ToString("N"));

    public string Digest(Guid clinic, string code)
    {
        Span<byte> key = stackalloc byte[32];
        if (!Convert.TryFromBase64String(config["Activation:LookupKey"] ?? "", key, out var length) || length != 32)
            throw new ReceptionError(503, "code_key_unavailable");
        return Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{clinic:N}/{code}")));
    }

    public string Seal(ActivationCode row, string code) => Protector(row).Protect(code);

    public string Open(ActivationCode row)
    {
        try { return Protector(row).Unprotect(row.ProtectedCode!); }
        catch (CryptographicException) { throw new ReceptionError(503, "code_unavailable"); }
    }
}
