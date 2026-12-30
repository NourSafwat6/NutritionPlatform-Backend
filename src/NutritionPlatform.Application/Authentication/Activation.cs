using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;

namespace NutritionPlatform.Application.Authentication;

public sealed record ValidateActivation([MaxLength(6)] string Code);
public sealed record ActivatePatient([MaxLength(2048)] string Ticket, string Username, [MaxLength(1024)] string Password);
public sealed record ActivationPreview(string Name, string Phone, string Gender, string Ticket);
public sealed record VerifiedIntake(Guid CodeId, string Name, string Phone, string Gender);
public sealed class ActivationError(string reason, int status = 400) : Exception(reason)
{
    public int Status { get; } = status;
}

public static class ActivationRules
{
    public static bool ValidCode(string value) => value.Length == 6 && value.All(char.IsAsciiDigit);

    public static bool ValidUsername(string value) =>
        Regex.IsMatch(value, @"\A[A-Za-z0-9._]{3,20}\z") &&
        !Regex.IsMatch(value, @"\A0?1[0-9]{9}\z");

    public static bool ValidPassword(string value) => value.Length is >= 8 and <= 1024 && value.Any(char.IsAsciiDigit);
}
