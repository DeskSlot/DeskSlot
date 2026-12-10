using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Reports;

/// <summary>Information about the logo for the screen: never the content.</summary>
public sealed record LogoInfo(LogoType Type, int Size, int Width, int Height);

/// <summary>
/// The logo of the organisation for the PDFs: JSON under the Settings key "logo", so it is in the database
/// and in every back-up, never a file in the program folder or the repository. Read fresh for every PDF. The audit line
/// names only added, replaced or removed, the type and the size.
/// </summary>
public sealed class LogoSettings(IDbContextFactory<AppDbContext> factory)
{
    internal const string KeyName = "logo";

    public async Task<LogoOptions?> GetOptionsAsync()
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == KeyName);
        if (row is null || row.Value.Length == 0) return null;
        try { return JsonSerializer.Deserialize<LogoOptions>(row.Value) is { Data.Length: > 0 } o ? o : null; }
        catch (JsonException) { return null; }
    }

    /// <summary>The logo for a PDF, or null: no logo, or a stored value that no longer passes the check (then the PDF is as without a logo).</summary>
    public async Task<ReportLogo?> GetAsync()
    {
        var o = await GetOptionsAsync();
        if (o is null) return null;
        byte[] data;
        try { data = Convert.FromBase64String(o.Data); }
        catch (FormatException) { return null; }
        var check = LogoRules.Check(data);
        return check.Ok ? new ReportLogo(data, check.Width, check.Height) : null;
    }

    public async Task<LogoInfo?> InfoAsync() => await GetOptionsAsync() is { } o ? new LogoInfo(o.Type, o.Size, o.Width, o.Height) : null;

    /// <summary>Checks the file on its content and that the PDF can place it; null when saved, otherwise the Dutch message.</summary>
    public async Task<string?> SaveAsync(byte[] data, string who)
    {
        var check = LogoRules.Check(data);
        if (!check.Ok) return check.Error;
        // The check of the header is not all: PDFsharp must also be able to read the picture (for example not every PNG variant).
        try { LogoProbe.Render(new ReportLogo(data, check.Width, check.Height)); }
        catch (Exception) { return LogoTexts.NotPlaceable; }

        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        var replaced = row is not null && row.Value.Length > 0;
        var json = JsonSerializer.Serialize(new LogoOptions { Type = check.Type, Data = Convert.ToBase64String(data), Width = check.Width, Height = check.Height, Size = data.Length });
        if (row is null) db.Settings.Add(new Setting { Key = KeyName, Value = json });
        else row.Value = json;
        Audit.Add(db, who, AuditEvents.LogoSaved(replaced, check.Type, Math.Max(1, (data.Length + 1023) / 1024), check.Width, check.Height));
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>Removes the logo; false when there was none (then no audit line).</summary>
    public async Task<bool> RemoveAsync(string who)
    {
        await using var db = await factory.CreateDbContextAsync();
        var row = await db.Settings.FindAsync(KeyName);
        if (row is null || row.Value.Length == 0) return false;
        db.Settings.Remove(row);
        Audit.Add(db, who, AuditEvents.LogoRemoved());
        await db.SaveChangesAsync();
        return true;
    }
}

/// <summary>Renders a tiny PDF with the logo, to be sure PDFsharp can place it before it is saved.</summary>
internal static class LogoProbe
{
    public static void Render(ReportLogo logo)
    {
        var (doc, section) = ReportPdfLayout.NewDocument("logo");
        ReportPdfLayout.Header(section, "logo", "", DateTime.UnixEpoch, new ReportColors(), logo);
        section.AddParagraph(".");
        ReportPdfLayout.Save(doc);
    }
}
