using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using NutritionPlatform.Domain.Patients;

namespace NutritionPlatform.Application.Reception;

public sealed record SecretaryRequest([MaxLength(200)] string Username, [MaxLength(1024)] string InitialPassword, Guid? DefaultDoctorId = null);
public sealed record SecretaryCreated(Guid Id, string Username, Guid DefaultDoctorId);
public sealed record HealthInput(string[] Conditions, string[] LikedFoodIds, string? AllergyDetail = null, string? Notes = null);
public sealed record IntakeRequest([MaxLength(200)] string Name, string Phone, string Gender, string Goal,
    HealthInput Health, string? Age = null, string? Height = null, string? Weight = null, string? TemplateId = null)
{
    public Patient PatientFor(Guid tenant, Guid actor, Guid doctor, DateTimeOffset now)
    {
        var digits = Regex.Replace(Phone, "[^0-9]", "");
        var normalized = digits.Length == 12 && digits.StartsWith("20", StringComparison.Ordinal) ? "0" + digits[2..]
            : digits.Length == 10 && digits.StartsWith('1') ? "0" + digits : digits;
        if (Name.Count(c => !char.IsWhiteSpace(c)) < 3 || Name.Any(char.IsDigit) ||
            !Regex.IsMatch(normalized, "^01[0125][0-9]{8}$") || Gender is not ("male" or "female") ||
            Goal is not ("إنقاص وزن" or "تغذية علاجية" or "زيادة وزن" or "تثبيت وزن") ||
            Health?.LikedFoodIds is not { Length: > 0 } || Health.Conditions == null ||
            Health.LikedFoodIds.Concat(Health.Conditions).Any(string.IsNullOrWhiteSpace))
            throw new ReceptionError(400, "invalid_intake");

        static decimal? Measure(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            if (!decimal.TryParse(value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n)
                || n <= 0 || n > 9999.99m || decimal.Round(n, 2) != n)
                throw new ReceptionError(400, "invalid_measurement");
            return n;
        }
        return new Patient
        {
            TenantId = tenant, CreatedByUserId = actor, AssignedDoctorId = doctor, CreatedAt = now,
            FullName = Name.Trim(), PhoneNumber = normalized, Goal = Goal,
            Gender = Gender == "male" ? PatientGender.Male : PatientGender.Female,
            Age = string.IsNullOrWhiteSpace(Age) ? null : short.TryParse(Age, out var n) && n >= 0
                ? n : throw new ReceptionError(400, "invalid_age"),
            HeightCm = Measure(Height), InitialWeightKg = Measure(Weight),
            AllergyDetails = Health.AllergyDetail, HealthNotes = Health.Notes
        };
    }
}

public sealed record Counts(int Pending, int Activated, int Expired);
public sealed record Card(Guid Id, string Name, string Phone, string Gender, string Goal, string? Code,
    DateTimeOffset CodeIssuedAt, DateTimeOffset CodeExpiresAt, DateTimeOffset? ActivatedAt,
    string? Username, string Status);
public sealed class ReceptionError(int status, string error) : Exception(error)
{
    public int Status { get; } = status;
}

public interface ICodeVault
{
    string Digest(Guid clinic, string code);
    string Seal(ActivationCode row, string code);
    string Open(ActivationCode row);
}

public interface IReception
{
    Task<SecretaryCreated> AddSecretary(SecretaryRequest input, CancellationToken ct);
    Task<Counts> Dashboard(CancellationToken ct);
    Task<Card[]> Search(string? q, int page, int pageSize, CancellationToken ct);
    Task<Card> Register(IntakeRequest input, CancellationToken ct);
    Task<Card> RegisterByDoctor(IntakeRequest input, Guid? registrationId, CancellationToken ct);
    Task<Card> Reissue(Guid id, CancellationToken ct);
}
