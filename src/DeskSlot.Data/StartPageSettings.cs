using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>One saved version of the start page texts. The highest Number is the current text.</summary>
public record StartPageVersion(int Number, string Title, string Subtitle, string Body, DateTime WhenUtc, string Who, string Note)
{
    [JsonIgnore] public StartPageText Text => new(Title, Subtitle, Body);
}

/// <summary>
/// Start page texts (FO 9.3), stored as JSON under the Settings key "startPage" together with the 10 previous
/// versions. Restoring a version or the default creates a new version, so that can be undone as well.
/// </summary>
public class StartPageSettings
{
    private const string KeyName = "startPage";
    public const int PreviousVersionsKept = 10;

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly TimeProvider _time;

    public StartPageSettings(IDbContextFactory<AppDbContext> factory, TimeProvider time)
    {
        _factory = factory;
        _time = time;
    }

    /// <summary>The current text, or the default if nothing is stored.</summary>
    public async Task<StartPageText> GetCurrentAsync() =>
        (await GetVersionsAsync()).FirstOrDefault()?.Text ?? StartPageText.Standard;

    /// <summary>All stored versions, newest (= current) first.</summary>
    public async Task<List<StartPageVersion>> GetVersionsAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Read(await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName));
    }

    public Task<(StartPageVersion? Saved, List<string> Errors)> SaveAsync(StartPageText input, string who) =>
        SaveCoreAsync(input, who, "gewijzigd", AuditEvents.StartPageSaved);

    // note: the note of the version on the tab Startpagina (unchanged); audit: the audit line.
    private async Task<(StartPageVersion? Saved, List<string> Errors)> SaveCoreAsync(StartPageText input, string who, string note, Func<int, string, AuditEvent> audit)
    {
        var clean = StartPageText.Clean(input);
        var errors = StartPageText.Validate(clean);
        if (errors.Count > 0) return (null, errors);

        await using var db = await _factory.CreateDbContextAsync();
        var setting = await db.Settings.FindAsync(KeyName);
        var versions = Read(setting);
        var saved = new StartPageVersion((versions.FirstOrDefault()?.Number ?? 0) + 1, clean.Title, clean.Subtitle, clean.Body,
            _time.GetUtcNow().UtcDateTime, who, note);
        versions.Insert(0, saved);
        var json = JsonSerializer.Serialize(versions.Take(PreviousVersionsKept + 1).ToList());

        if (setting is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else setting.Value = json;
        Audit.Add(db, who, audit(saved.Number, saved.Title));
        await db.SaveChangesAsync();
        return (saved, new List<string>());
    }

    /// <summary>Restores an earlier version as a new version. Unknown number: error code "NotFound".</summary>
    public async Task<(StartPageVersion? Saved, List<string> Errors)> RestoreAsync(int nr, string who)
    {
        var old = (await GetVersionsAsync()).FirstOrDefault(v => v.Number == nr);
        return old is null ? (null, new List<string> { "NotFound" }) : await SaveCoreAsync(old.Text, who, $"versie {nr} teruggezet", (n, t) => AuditEvents.StartPageRestored(nr, n, t));
    }

    public Task<(StartPageVersion? Saved, List<string> Errors)> RestoreStandardAsync(string who) =>
        SaveCoreAsync(StartPageText.Standard, who, "standaardtekst hersteld", AuditEvents.StartPageStandard);

    private static List<StartPageVersion> Read(Setting? s) =>
        s is null ? new() : JsonSerializer.Deserialize<List<StartPageVersion>>(s.Value) ?? new();
}
