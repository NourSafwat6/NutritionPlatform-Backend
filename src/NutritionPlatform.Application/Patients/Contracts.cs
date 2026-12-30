using System.Text.Json.Serialization;

namespace NutritionPlatform.Application.Patients;

public sealed record Decision([property: JsonRequired] bool Accept);
public sealed record Registration(Guid Id, string Name, string Phone, short? Age, string Goal,
    string Source, string Status, Guid? PatientId);
public sealed record NewPatient(Guid Id, string Name, string ActivationCode, DateTimeOffset CodeExpiresAt);
public sealed record PatientRow(Guid Id, string Name, string Phone, string Gender, string Status,
    int? Day, int? Block, int? Adherence, DateTimeOffset? LastLog, DateOnly? Next, bool Activated);
public sealed record PatientPage(PatientRow[] Items, int Total, int NeedsFollowUp, int Matching);
public sealed record Health(string[] Conditions, string? AllergyDetail, string? Notes,
    string[] LikedFoodIds, string[] DislikedFoodIds);
public sealed record PatientProfile(PatientRow Row, short? Age, string Goal, decimal? Height, decimal? Weight,
    decimal? StartWeight, decimal? TargetWeight, string? TemplateId, string? TemplateName, Health Health,
    int? TotalDays, int? Blocks, int? DaysPerBlock, int FollowUpsCount);
public sealed record Preferences(string Language, [property: JsonRequired] bool Meals,
    [property: JsonRequired] bool Water, [property: JsonRequired] bool Followup,
    [property: JsonRequired] bool Doctor, [property: JsonRequired] bool Tips)
{
    public static Preferences Defaults => new("ar", true, true, true, true, false);
}

public interface IPatientManagement
{
    Task<PatientPage> List(string? q, string filter, int page, int pageSize, CancellationToken ct);
    Task<PatientProfile> Profile(Guid? id, CancellationToken ct);
    Task<Registration[]> Requests(string status, CancellationToken ct);
    Task<Registration> Decide(Guid id, bool accept, CancellationToken ct);
    Task<Preferences> Settings(Preferences? input, CancellationToken ct);
}
