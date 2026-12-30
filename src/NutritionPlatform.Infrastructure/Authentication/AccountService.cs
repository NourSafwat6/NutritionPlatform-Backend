using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;
using NutritionPlatform.Infrastructure.Tenancy;

namespace NutritionPlatform.Infrastructure.Authentication;

internal sealed partial class AccountService(AppDbContext current, Catalog catalog, DbContextOptions<AppDbContext> options,
    NutritionPlatform.Application.Reception.ICodeVault vault,
    IPasswords passwords, IRecoveryDelivery delivery, AuthSettings settings, TimeProvider clock) : IAccountService
{
    private sealed record ClinicScope(Guid? TenantId) : ITenantContext;
    private DateTimeOffset Now => clock.GetUtcNow();
    private static string Secret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    private static string Digest(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    // Before authentication only the host's registered slug can select the scope.
    private async Task<AppDbContext?> OpenAsync(string slug)
    {
        if (!Tenant.ValidSlug(slug)) return null;
        var id = await catalog.Set<Tenant>().Where(x => x.Slug == slug).Select(x => x.TenantId).SingleOrDefaultAsync();
        return id == Guid.Empty ? null : new AppDbContext(options, new ClinicScope(id));
    }

    private static async Task<TenantMembership?> FindAsync(AppDbContext db, string input)
    {
        var name = input.Trim().Normalize().ToUpperInvariant();
        var phone = name.Replace(" ", "").Replace("-", "");
        if (phone.StartsWith("+20", StringComparison.Ordinal)) phone = "0" + phone[3..];
        if (phone.Length == 10 && phone.StartsWith('1')) phone = "0" + phone;
        var members = db.Set<TenantMembership>().Include(m => m.Account);
        if (phone.Length != 11 || !phone.StartsWith("01", StringComparison.Ordinal) || !phone.All(char.IsAsciiDigit))
            return await members.SingleOrDefaultAsync(m => m.NormalizedUsername == name);

        var ids = await db.Set<Patient>().Where(p => p.PhoneNumber == phone).Select(p => p.UserId).Take(2).ToListAsync();
        if (ids.Count != 1 || ids[0] == null || await members.AnyAsync(m => m.NormalizedUsername == name)) return null;
        var id = ids[0];
        return await members.SingleOrDefaultAsync(m => m.UserId == id && m.Role == MemberRole.Patient);
    }

    private static void Audit(AppDbContext db, Guid? user, string action, DateTimeOffset now) =>
        db.Add(new AuditLog { TenantId = db.CurrentTenantId, ActorId = user, Action = action,
            EntityType = "Account", OccurredAt = now });

    private static async Task<Profile?> ProfileAsync(AppDbContext db, TenantMembership member)
    {
        Guid? patientId = null;
        if (member.Role == MemberRole.Patient)
        {
            patientId = await db.Set<Patient>().Where(p => p.UserId == member.UserId)
                .Select(p => (Guid?)p.Id).SingleOrDefaultAsync();
            if (patientId == null) return null;
        }
        return new Profile(member.NormalizedUsername, member.DisplayName, member.Role.ToString(), patientId);
    }

    public async Task<LoginResult?> LoginAsync(string slug, LoginRequest request, string? device)
    {
        for (var attempt = 0; attempt < settings.MaxFailures + 1; attempt++)
        {
            await using var db = await OpenAsync(slug);
            var member = db == null ? null : await FindAsync(db, request.Username);
            var valid = passwords.Matches(member?.Account, request.Password);
            if (db == null || member == null) return null;
            var account = member.Account;
            var now = Now;
            if (account.LockedUntil > now) return null;
            if (account.LockedUntil != null)
            {
                account.FailedAttempts = 0;
                account.LockedUntil = null;
            }
            try
            {
                if (!valid || !string.Equals(member.Role.ToString(), request.Role, StringComparison.Ordinal))
                {
                    if (++account.FailedAttempts >= settings.MaxFailures)
                        account.LockedUntil = now.AddMinutes(settings.LockMinutes);
                    Audit(db, member.UserId, "login_denied", now);
                    await db.SaveChangesAsync();
                    return null;
                }
                account.FailedAttempts = 0;
                account.UpdatedAt = now;
                var persistent = request.RememberMe && member.Role != MemberRole.Secretary;
                var expiry = persistent ? now.AddDays(member.Role == MemberRole.Patient ? settings.PatientDays : settings.StaffDays)
                    : now.AddHours(settings.SessionHours);
                return await IssueAsync(db, member, now, expiry, persistent, device, null);
            }
            catch (DbUpdateConcurrencyException) { /* Reload lockout and credentials before retrying. */ }
        }
        return null;
    }

    private static async Task<LoginResult?> IssueAsync(AppDbContext db, TenantMembership member,
        DateTimeOffset now, DateTimeOffset expiry, bool persistent, string? device, UserSession? previous,
        Profile? enrollment = null)
    {
        var profile = enrollment ?? await ProfileAsync(db, member);
        if (profile == null) return null;
        var raw = Secret();
        var session = new UserSession
        {
            TenantId = member.TenantId, UserId = member.UserId, RefreshTokenHash = Digest(raw),
            Device = device?.Length > 256 ? device[..256] : device, IssuedAt = now, ExpiresAt = expiry,
            Persistent = persistent, FamilyId = previous?.FamilyId ?? Guid.NewGuid()
        };
        if (previous != null)
        {
            previous.RevokedAt = now;
            previous.ReplacedById = session.Id;
        }
        db.Add(session);
        Audit(db, member.UserId, previous == null ? "login" : "refresh", now);
        await db.SaveChangesAsync();
        return new(profile, member.UserId, member.TenantId, session.FamilyId, raw, expiry, persistent);
    }

    public async Task<LoginResult?> RotateAsync(string slug, string token)
    {
        await using var db = await OpenAsync(slug);
        if (db == null || token.Length != 64) return null;
        var hash = Digest(token);
        var old = await db.Set<UserSession>().SingleOrDefaultAsync(s => s.RefreshTokenHash == hash);
        if (old == null || old.ExpiresAt <= Now) return null;
        try
        {
            if (old.RevokedAt != null)
            {
                if (old.ReplacedById != null)
                {
                    await RevokeRowsAsync(db, old.UserId, old.FamilyId);
                    Audit(db, old.UserId, "refresh_replay", Now);
                    await db.SaveChangesAsync();
                }
                return null;
            }
            var member = await db.Set<TenantMembership>().SingleAsync(m => m.UserId == old.UserId);
            return await IssueAsync(db, member, Now, old.ExpiresAt, old.Persistent, old.Device, old);
        }
        catch (DbUpdateConcurrencyException) { return null; }
    }

    public async Task<bool> IsActiveAsync(Guid user, Guid family, string role)
    {
        var now = Now;
        return await current.Set<UserSession>().AnyAsync(s => s.UserId == user && s.FamilyId == family
            && s.RevokedAt == null && s.ExpiresAt > now)
            && (await current.Set<TenantMembership>().SingleAsync(m => m.UserId == user)).Role.ToString() == role;
    }

    public async Task<Profile?> MeAsync(Guid user) =>
        await ProfileAsync(current, await current.Set<TenantMembership>().SingleAsync(x => x.UserId == user));

    public Task<List<SessionInfo>> SessionsAsync(Guid user, Guid currentFamily)
    {
        var now = Now;
        return current.Set<UserSession>().Where(s => s.UserId == user && s.RevokedAt == null && s.ExpiresAt > now)
            .Select(s => new SessionInfo(s.FamilyId, s.Device, s.IssuedAt, s.ExpiresAt, s.FamilyId == currentFamily))
            .ToListAsync();
    }

    private async Task RevokeRowsAsync(AppDbContext db, Guid user, Guid? family)
    {
        foreach (var row in await db.Set<UserSession>().Where(s => s.UserId == user && s.RevokedAt == null
                     && (family == null || s.FamilyId == family)).ToListAsync())
            row.RevokedAt = Now;
    }

    public async Task RevokeAsync(Guid user, Guid? family)
    {
        await RevokeRowsAsync(current, user, family);
        Audit(current, user, family == null ? "logout_all" : "logout", Now);
        await current.SaveChangesAsync();
    }

    public async Task RequestResetAsync(string slug, string identifier)
    {
        if (!delivery.Enabled) return;
        await using var db = await OpenAsync(slug);
        if (db == null) return;
        var member = await FindAsync(db, identifier);
        if (member?.Account.PasswordHash == null) return;
        var now = Now;
        var raw = Secret();
        var expires = now.AddMinutes(settings.ResetMinutes);
        await InvalidateLinksAsync(db, member.UserId);
        member.Account.UpdatedAt = now;
        db.Add(new PasswordResetToken { TenantId = member.TenantId, UserId = member.UserId,
            TokenHash = Digest(raw), IssuedAt = now, ExpiresAt = expires });
        Audit(db, member.UserId, "recovery_requested", now);
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateConcurrencyException) { return; }
        await delivery.DeliverAsync(member.TenantId, member.UserId, raw, expires);
    }

    private async Task InvalidateLinksAsync(AppDbContext db, Guid user)
    {
        foreach (var link in await db.Set<PasswordResetToken>().Where(x => x.UserId == user &&
                     x.UsedAt == null && x.RevokedAt == null).ToListAsync())
            link.RevokedAt = Now;
    }

    private Task<PasswordResetToken?> LinkAsync(AppDbContext db, string token)
    {
        var hash = Digest(token);
        var now = Now;
        return db.Set<PasswordResetToken>().SingleOrDefaultAsync(x => x.TokenHash == hash &&
            x.UsedAt == null && x.RevokedAt == null && x.ExpiresAt > now);
    }

    public async Task<DateTimeOffset?> ValidateAsync(string slug, string token)
    {
        await using var db = await OpenAsync(slug);
        return db == null ? null : (await LinkAsync(db, token))?.ExpiresAt;
    }

    public async Task<bool> ResetAsync(string slug, ResetRequest request)
    {
        await using var db = await OpenAsync(slug);
        if (db == null) return false;
        var link = await LinkAsync(db, request.Token);
        if (link == null) return false;
        var user = await db.Set<User>().SingleAsync(u => u.Id == link.UserId);
        link.UsedAt = Now;
        return await ReplaceAsync(db, user, request.NewPassword, request.ConfirmPassword);
    }

    public async Task<bool> ChangeAsync(Guid user, ChangeRequest request)
    {
        var account = await current.Set<User>().SingleAsync(u => u.Id == user);
        return passwords.Matches(account, request.CurrentPassword)
            && await ReplaceAsync(current, account, request.NewPassword, request.ConfirmPassword);
    }

    private async Task<bool> ReplaceAsync(AppDbContext db, User account, string password, string confirm)
    {
        if (!PasswordPolicy.Accepts(password, confirm)) return false;
        account.PasswordHash = passwords.Hash(account, password);
        account.SecurityStamp = Secret();
        account.FailedAttempts = 0;
        account.LockedUntil = null;
        account.UpdatedAt = Now;
        await InvalidateLinksAsync(db, account.Id);
        await RevokeRowsAsync(db, account.Id, null);
        Audit(db, account.Id, "password_changed", Now);
        try { await db.SaveChangesAsync(); return true; }
        catch (DbUpdateConcurrencyException) { return false; }
    }
}
