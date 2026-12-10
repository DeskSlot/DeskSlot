using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

public record AnnouncementSaveResult(bool Ok, List<string> Errors, string Changes = "");

/// <summary>
/// The announcement banner: stored as JSON under the Settings key "announcement",
/// always read fresh, so a change applies at once. No migration; the daily backup copies the Settings table with it.
/// </summary>
public sealed class AnnouncementSettings
{
    internal const string KeyName = "announcement";
    private readonly IDbContextFactory<AppDbContext> _factory;

    public AnnouncementSettings(IDbContextFactory<AppDbContext> factory) => _factory = factory;

    /// <summary>The stored announcement, or the default (off, Info, no text) when nothing is stored.</summary>
    public async Task<AnnouncementOptions> GetAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName)) ?? new AnnouncementOptions();
    }

    /// <summary>The announcement to show today, or null when none is active.</summary>
    public async Task<AnnouncementOptions?> GetActiveAsync(DateOnly today)
    {
        var o = await GetAsync();
        return AnnouncementRules.IsActive(o, today) ? o : null;
    }

    /// <summary>Validates and saves; an audit line with the changed fields (the text may be in it: it is not personal data).</summary>
    public async Task<AnnouncementSaveResult> SaveAsync(AnnouncementOptions input, string who)
    {
        var clean = AnnouncementRules.Clean(input);
        var errors = AnnouncementRules.Validate(clean);
        if (errors.Count > 0) return new AnnouncementSaveResult(false, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var old = Read(row) ?? new AnnouncementOptions();
        var changes = AnnouncementRules.Changes(old, clean);
        if (changes.Count == 0) return new AnnouncementSaveResult(true, new List<string>(), AnnouncementTexts.NoChanges);

        var json = JsonSerializer.Serialize(clean);
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        var e = AuditEvents.AnnouncementChanged(changes);
        Audit.Add(db, who, e);
        await db.SaveChangesAsync();
        return new AnnouncementSaveResult(true, new List<string>(), e.Text);
    }

    private static AnnouncementOptions? Read(Setting? s)
    {
        if (s is null) return null;
        try { return JsonSerializer.Deserialize<AnnouncementOptions>(s.Value); }
        catch (JsonException) { return null; }   // a damaged value shows no banner rather than an error on every page
    }
}
