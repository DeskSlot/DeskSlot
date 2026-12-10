using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>
/// The table People: the last known address per user key. One upsert in SQL (INSERT ... ON CONFLICT), so a
/// booking and the calendar worker can never collide on a new row. The clean-up task for the retention period removes
/// rows that were not used for longer than the period (RetentionSelection.People).
/// </summary>
public static class PeopleStore
{
    /// <summary>When booking, in the booking's transaction: the address from the login. An empty address changes nothing.</summary>
    public static async Task RememberAsync(AppDbContext db, string sam, string email)
    {
        email = (email ?? "").Trim();
        if (email.Length == 0) return;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO People (Sam, Email) VALUES ({sam}, {email}) ON CONFLICT(Sam) DO UPDATE SET Email = excluded.Email");
    }

    /// <summary>After the directory answered: the address it found (or null to keep the address) and the moment.</summary>
    public static async Task CheckedAsync(AppDbContext db, string sam, string? foundEmail, string fallbackEmail, DateTime nowUtc)
    {
        var email = (foundEmail ?? fallbackEmail).Trim();
        if (foundEmail is null)
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO People (Sam, Email, CheckedUtc) VALUES ({sam}, {email}, {nowUtc}) ON CONFLICT(Sam) DO UPDATE SET CheckedUtc = excluded.CheckedUtc");
        else
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO People (Sam, Email, CheckedUtc) VALUES ({sam}, {email}, {nowUtc}) ON CONFLICT(Sam) DO UPDATE SET Email = excluded.Email, CheckedUtc = excluded.CheckedUtc");
    }

    public static async Task<string?> KnownAddressAsync(AppDbContext db, string sam, CancellationToken ct) =>
        await db.People.AsNoTracking().Where(p => p.Sam == sam).Select(p => p.Email).FirstOrDefaultAsync(ct);

    /// <summary>
    /// The first name for {aanhef}, read when the mail is made (never stored per appointment). Null for a
    /// key without a row in Users (a test user in Development): {aanhef} then falls back on the name of the appointment.
    /// </summary>
    public static async Task<string?> GivenNameAsync(IDbContextFactory<AppDbContext> factory, string sam, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(sam)) return null;
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Users.AsNoTracking().Where(u => u.Id == sam).Select(u => u.GivenName).FirstOrDefaultAsync(ct);
    }
}
