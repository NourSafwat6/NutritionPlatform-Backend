using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Infrastructure.Authentication;

internal sealed partial class AccountService
{
    private static void EnsureAvailable(ActivationCode? row, Patient? patient, DateTimeOffset now)
    {
        if (row == null || patient == null || row.RevokedAt != null || row.IssuedAt > now)
            throw new ActivationError("wrong");
        if (row.UsedAt != null || patient.UserId != null) throw new ActivationError("used");
        if (row.ExpiresAt <= now) throw new ActivationError("expired");
    }

    public async Task<VerifiedIntake> ValidateAsync(string slug, string code, CancellationToken ct)
    {
        if (!ActivationRules.ValidCode(code)) throw new ActivationError("wrong");
        await using var db = await OpenAsync(slug) ?? throw new ActivationError("wrong");
        string digest;
        try { digest = vault.Digest(db.CurrentTenantId, code); }
        catch (ReceptionError) { throw new ActivationError("code_unavailable", 503); }

        var row = await db.Set<ActivationCode>().AsNoTracking().Where(x => x.CodeHash == digest)
            .OrderByDescending(x => x.IssuedAt).FirstOrDefaultAsync(ct);
        if (row == null) throw new ActivationError("wrong");
        var patient = await db.Set<Patient>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == row.PatientId, ct)
            ?? throw new ActivationError("wrong");
        EnsureAvailable(row, patient, Now);
        return new(row.Id, patient.FullName, patient.PhoneNumber,
            patient.Gender == PatientGender.Male ? "male" : "female");
    }

    public async Task<LoginResult> ActivateAsync(string slug, Guid codeId, ActivatePatient input,
        string? device, CancellationToken ct)
    {
        var username = input.Username.Trim();
        if (!ActivationRules.ValidUsername(username)) throw new ActivationError("invalid_username");
        if (!ActivationRules.ValidPassword(input.Password)) throw new ActivationError("invalid_password");

        await using var db = await OpenAsync(slug) ?? throw new ActivationError("wrong");
        var row = await db.Set<ActivationCode>().SingleOrDefaultAsync(x => x.Id == codeId, ct)
            ?? throw new ActivationError("wrong");
        var patient = await db.Set<Patient>().SingleOrDefaultAsync(p => p.Id == row.PatientId, ct)
            ?? throw new ActivationError("wrong");
        EnsureAvailable(row, patient, Now);
        var member = new TenantMembership(db.CurrentTenantId, Guid.NewGuid(), username, MemberRole.Patient,
            displayName: patient.FullName);
        if (await db.Set<TenantMembership>().AnyAsync(m => m.NormalizedUsername == member.NormalizedUsername, ct))
            throw new ActivationError("username", 409);

        member.Account.PasswordHash = passwords.Hash(member.Account, input.Password);
        member.Account.SecurityStamp = Secret();
        var now = Now;
        EnsureAvailable(row, patient, now);
        db.EnrollPatient(member, patient, row, now);
        Audit(db, member.UserId, "patient_activated", now);
        var profile = new Profile(member.NormalizedUsername, patient.FullName, "Patient", patient.Id);
        try
        {
            // One EF save includes both rowversion checks, the new identity, audit and session.
            return await IssueAsync(db, member, now, now.AddHours(settings.SessionHours), false,
                device, null, profile) ?? throw new ActivationError("wrong");
        }
        catch (DbUpdateConcurrencyException)
        {
            var latest = await db.Set<ActivationCode>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == codeId, ct);
            throw new ActivationError(latest?.UsedAt != null ? "used" : "wrong");
        }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (await db.Set<ActivationCode>().AsNoTracking().AnyAsync(c => c.Id == codeId && c.UsedAt != null, ct))
                throw new ActivationError("used");
            throw new ActivationError("username", 409);
        }
    }
}
