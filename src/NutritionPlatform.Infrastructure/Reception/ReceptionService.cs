using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Abstractions;
using NutritionPlatform.Application.Authentication;
using NutritionPlatform.Application.Reception;
using NutritionPlatform.Domain.Accounts;
using NutritionPlatform.Domain.Nutrition;
using NutritionPlatform.Domain.Patients;
using NutritionPlatform.Domain.Tenants;
using NutritionPlatform.Infrastructure.Persistence;

namespace NutritionPlatform.Infrastructure.Reception;

internal sealed class ReceptionService(AppDbContext db, TenantContext scope, TimeProvider clock,
    ICodeVault vault, IPasswords passwords) : IReception
{
    private TenantMembership Actor => scope.Member ?? throw new ReceptionError(403, "forbidden");
    private Guid Clinic => Actor.TenantId;
    private DateTimeOffset Now => clock.GetUtcNow();

    private async Task<Guid> Doctor(CancellationToken ct)
    {
        if (Actor.Role != MemberRole.Secretary) throw new ReceptionError(403, "forbidden");
        if (Actor.DefaultDoctorId is not Guid id || !await IsDoctor(id, ct))
            throw new ReceptionError(409, "doctor_assignment_required");
        return id;
    }

    private Task<bool> IsDoctor(Guid id, CancellationToken ct) =>
        db.Set<TenantMembership>().AnyAsync(m => m.UserId == id && m.Role == MemberRole.Doctor, ct);

    private void Audit(string action, Guid? id = null, string entity = "Patient") =>
        db.Add(new AuditLog { TenantId = Clinic, ActorId = Actor.UserId, EntityId = id,
            Action = action, EntityType = entity, OccurredAt = Now });

    private async Task Save(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ReceptionError(409, "record_changed"); }
        catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
        { throw new ReceptionError(409, "duplicate_or_conflict"); }
    }

    public async Task<SecretaryCreated> AddSecretary(SecretaryRequest input, CancellationToken ct)
    {
        if (!Actor.CanCreateStaff(Clinic, MemberRole.Secretary)) throw new ReceptionError(403, "forbidden");
        var doctor = input.DefaultDoctorId ?? Actor.UserId;
        if (!await IsDoctor(doctor, ct) || string.IsNullOrWhiteSpace(input.Username) ||
            !PasswordPolicy.Accepts(input.InitialPassword, input.InitialPassword))
            throw new ReceptionError(400, "invalid_staff");
        var member = new TenantMembership(Clinic, Guid.NewGuid(), input.Username, MemberRole.Secretary,
            defaultDoctorId: doctor);
        member.Account.PasswordHash = passwords.Hash(member.Account, input.InitialPassword);
        db.Add(member);
        Audit("Secretary.Created", member.UserId, "TenantMembership");
        await Save(ct);
        return new(member.UserId, member.NormalizedUsername, doctor);
    }

    private sealed class Row
    {
        public Guid Id { get; init; }
        public required string Name { get; init; }
        public required string Phone { get; init; }
        public PatientGender Gender { get; init; }
        public required string Goal { get; init; }
        public Guid? User { get; init; }
        public string? Username { get; init; }
        public required ActivationCode Code { get; init; }
    }

    private IQueryable<Row> Rows(Guid doctor) =>
        from p in db.Set<Patient>().AsNoTracking()
        join c in db.Set<ActivationCode>().AsNoTracking() on p.Id equals c.PatientId
        where p.AssignedDoctorId == doctor && c.RevokedAt == null
        select new Row { Id = p.Id, Name = p.FullName, Phone = p.PhoneNumber, Gender = p.Gender, Goal = p.Goal, User = p.UserId,
            Username = db.Set<TenantMembership>().Where(m => m.UserId == p.UserId && m.Role == MemberRole.Patient)
                .Select(m => m.NormalizedUsername).FirstOrDefault(), Code = c };

    private Card Display(Row row, DateTimeOffset now)
    {
        var c = row.Code;
        var status = row.User != null || c.UsedAt != null ? "activated" : c.ExpiresAt <= now ? "expired" : "pending";
        return new(row.Id, row.Name, row.Phone, row.Gender == PatientGender.Male ? "male" : "female",
            row.Goal, c.ProtectedCode == null ? null : vault.Open(c), c.IssuedAt, c.ExpiresAt,
            c.UsedAt, row.Username, status);
    }

    public async Task<Counts> Dashboard(CancellationToken ct)
    {
        var now = Now;
        var rows = Rows(await Doctor(ct));
        return await rows.GroupBy(_ => 1).Select(g => new Counts(
            g.Count(x => x.User == null && x.Code.UsedAt == null && x.Code.ExpiresAt > now),
            g.Count(x => x.User != null || x.Code.UsedAt != null),
            g.Count(x => x.User == null && x.Code.UsedAt == null && x.Code.ExpiresAt <= now)))
            .SingleOrDefaultAsync(ct) ?? new Counts(0, 0, 0);
    }

    public async Task<Card[]> Search(string? q, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100 || page > int.MaxValue / pageSize)
            throw new ReceptionError(400, "invalid_page");
        var rows = Rows(await Doctor(ct));
        var term = q?.Trim();
        if (!string.IsNullOrEmpty(term))
            rows = rows.Where(r => r.Name.Contains(term) || r.Phone.Contains(term));
        var data = await rows.OrderByDescending(r => r.Code.IssuedAt).ThenBy(r => r.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        foreach (var row in data) Audit("Intake.Viewed", row.Id);
        await Save(ct);
        var now = Now;
        return data.Select(r => Display(r, now)).ToArray();
    }

    public async Task<Card> Register(IntakeRequest input, CancellationToken ct) =>
        await RegisterCore(input, await Doctor(ct), null, ct);

    public async Task<Card> RegisterByDoctor(IntakeRequest input, Guid? registrationId, CancellationToken ct)
    {
        if (Actor.Role != MemberRole.Doctor) throw new ReceptionError(403, "forbidden");
        if (!registrationId.HasValue) return await RegisterCore(input, Actor.UserId, null, ct);

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var request = await db.Set<RegistrationRequest>().SingleOrDefaultAsync(
            r => r.Id == registrationId && r.AssignedDoctorId == Actor.UserId, ct)
            ?? throw new ReceptionError(404, "registration_not_found");
        if (request.Status != "accepted" || request.DecidedById != Actor.UserId || request.PatientId != null)
            throw new ReceptionError(409, "registration_not_available");

        // Claim this rowversion before inserting dependents. A failed intake rolls back the claim.
        db.Entry(request).Property(r => r.Status).IsModified = true;
        await Save(ct);
        var result = await RegisterCore(input, Actor.UserId, request, ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<Card> RegisterCore(IntakeRequest input, Guid doctor, RegistrationRequest? request,
        CancellationToken ct)
    {
        var p = input.PatientFor(Clinic, Actor.UserId, doctor, Now);
        if (request != null)
        {
            request.PatientId = p.Id;
            Audit("Registration.Linked", request.Id, "RegistrationRequest");
        }
        var conditions = input.Health.Conditions.Distinct().ToArray();
        var foods = input.Health.LikedFoodIds.Distinct().ToArray();
        var healthIds = conditions.Length == 0 ? Array.Empty<Guid>() : await db.Set<HealthCondition>()
            .Where(x => conditions.Contains(x.Code)).Select(x => x.Id).ToArrayAsync(ct);
        var foodIds = await db.Set<Food>().Where(x => foods.Contains(x.Code)).Select(x => x.Id).ToArrayAsync(ct);
        if (healthIds.Length != conditions.Length || foodIds.Length != foods.Length)
            throw new ReceptionError(400, "invalid_intake_selection");

        if (input.TemplateId is not (null or "none"))
            p.SelectedTemplateId = await db.Set<PlanTemplate>()
                .Where(t => t.Code == input.TemplateId && t.Status == "Published")
                .Select(t => (Guid?)t.Id).SingleOrDefaultAsync(ct)
                ?? throw new ReceptionError(400, "invalid_template");
        db.Add(p);
        foreach (var id in healthIds)
            db.Add(new PatientCondition { TenantId = Clinic, PatientId = p.Id, ConditionId = id });
        foreach (var id in foodIds)
            db.Add(new PatientFoodPreference { TenantId = Clinic, PatientId = p.Id, FoodId = id });
        Audit("Intake.Created", p.Id);
        return await Issue(p, ct);
    }

    public async Task<Card> Reissue(Guid id, CancellationToken ct)
    {
        var doctor = await Doctor(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var p = await db.Set<Patient>().SingleOrDefaultAsync(x => x.Id == id && x.AssignedDoctorId == doctor, ct)
            ?? throw new ReceptionError(404, "intake_not_found");
        if (p.UserId != null) throw new ReceptionError(409, "already_activated");
        var prior = await db.Set<ActivationCode>().SingleOrDefaultAsync(x => x.PatientId == id && x.RevokedAt == null, ct)
            ?? throw new ReceptionError(404, "intake_not_found");
        if (prior.UsedAt != null) throw new ReceptionError(409, "already_activated");
        prior.RevokedAt = Now;
        prior.ProtectedCode = null;
        p.UpdatedAt = Now;
        await Save(ct);
        Audit("Intake.CodeReissued", p.Id);
        var card = await Issue(p, ct);
        await transaction.CommitAsync(ct);
        return card;
    }

    private async Task<Card> Issue(Patient p, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            var code = RandomNumberGenerator.GetInt32(1000000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
            var digest = vault.Digest(Clinic, code);
            if (await db.Set<ActivationCode>().AnyAsync(c => c.CodeHash == digest, ct)) continue;
            var now = Now;
            var row = new ActivationCode { TenantId = Clinic, PatientId = p.Id, CodeHash = digest,
                IssuedByUserId = Actor.UserId, IssuedAt = now, ExpiresAt = now.AddDays(7) };
            row.ProtectedCode = vault.Seal(row, code);
            db.Add(row);
            await Save(ct);
            return new(p.Id, p.FullName, p.PhoneNumber, p.Gender == PatientGender.Male ? "male" : "female",
                p.Goal, code, row.IssuedAt, row.ExpiresAt, null, null, "pending");
        }
        throw new ReceptionError(503, "code_unavailable");
    }
}
