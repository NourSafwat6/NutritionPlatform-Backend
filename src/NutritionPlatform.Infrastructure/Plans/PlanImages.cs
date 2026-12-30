using NutritionPlatform.Domain.Accounts;
using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using NutritionPlatform.Application.Plans;
using NutritionPlatform.Domain.Plans;
using NutritionPlatform.Domain.Tenants;

namespace NutritionPlatform.Infrastructure.Plans;

internal sealed partial class PlanService
{
    private static string? PublicImage(string? url) =>
        url is { Length: <= 2048 } && (Regex.IsMatch(url, @"\A/food/[a-zA-Z0-9_-]+\.(jpg|jpeg|png|webp)\z") ||
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0)
        ? url : null;

    private static string Prefix(Guid patient) => $"/api/plan-images/{patient:D}/";
    private string Location(Guid patient, Guid key) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NutritionPlatform",
        "PlanImages", TenantId.ToString("N"), patient.ToString("N"), key.ToString("N"));

    private void ValidateImages(Guid id, PlanSlot[] slots)
    {
        var prefix = Prefix(id);
        foreach (var url in slots.SelectMany(s => s.Options.Select(o => o.Image).Append(s.Image)).Distinct())
        {
            if (url == null || PublicImage(url) != null) continue;
            if (!url.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(url[prefix.Length..], "N", out var key)
                || !File.Exists(Location(id, key))) throw new PlanError(400, "invalid_image");
        }
    }

    private static string Format(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 57 && data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
            && data[12..16].SequenceEqual("IHDR"u8) && data[^8..^4].SequenceEqual("IEND"u8)
            && BinaryPrimitives.ReadUInt32BigEndian(data[16..]) is > 0 and <= 8192
            && BinaryPrimitives.ReadUInt32BigEndian(data[20..]) is > 0 and <= 8192) return "image/png";
        if (data.Length >= 32 && data[0] == 255 && data[1] == 216 && data[2] == 255 && data[^2] == 255 && data[^1] == 217)
        {
            for (int i = 2; i + 9 < data.Length && data[i] == 255;)
            {
                var length = BinaryPrimitives.ReadUInt16BigEndian(data[(i + 2)..]);
                if (length < 2 || i + 2 + length >= data.Length) break;
                if (data[i + 1] is 192 or 193 or 194 && length >= 8 &&
                    BinaryPrimitives.ReadUInt16BigEndian(data[(i + 5)..]) is > 0 and <= 8192 &&
                    BinaryPrimitives.ReadUInt16BigEndian(data[(i + 7)..]) is > 0 and <= 8192) return "image/jpeg";
                i += length + 2;
            }
        }
        throw new PlanError(400, "invalid_image");
    }

    public async Task<PlanImage> Upload(Guid id, byte[] bytes, CancellationToken ct)
    {
        await Resolve(id, ct);
        Format(bytes);
        var key = Guid.NewGuid();
        var path = Location(id, key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            await File.WriteAllBytesAsync(path, bytes, ct);
            db.Add(new AuditLog { TenantId = TenantId, ActorId = Actor.UserId, EntityType = "PlanImage",
                EntityId = key, Action = "plan.image", OccurredAt = clock.GetUtcNow() });
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        return new(Prefix(id) + key.ToString("N"));
    }

    public async Task<ImageData> Image(Guid id, Guid key, CancellationToken ct)
    {
        if (Actor.Role == MemberRole.Patient)
        {
            var state = await Read(null, ct);
            if (state.Plan.PatientId != id) throw Missing();
            var blocks = state.Blocks.Where(b => b.BlockNumber <= state.Current.BlockNumber).Select(b => b.Id).ToArray();
            var url = Prefix(id) + key.ToString("N");
            var meals = from m in db.Set<PlanMeal>()
                        join d in db.Set<PlanDay>() on m.PlanDayId equals d.Id
                        where blocks.Contains(d.BlockId)
                        select m;
            if (!await meals.AnyAsync(m => m.ImageUrl == url || db.Set<MealOption>()
                .Any(o => o.MealId == m.Id && o.ImageUrl == url), ct)) throw Missing();
        }
        else await Resolve(id, ct);
        var path = Location(id, key);
        if (!File.Exists(path)) throw Missing();
        var bytes = await File.ReadAllBytesAsync(path, ct);
        return new(bytes, Format(bytes));
    }
}
