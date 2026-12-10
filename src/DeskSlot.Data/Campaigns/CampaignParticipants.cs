using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Campaigns;

public sealed record ParticipantPage(int Total, int Page, IReadOnlyList<ParticipantRow> Rows);

/// <summary>
/// The tab Deelnemers of a campaign: the participants with their state, the filter (also
/// "niet gereageerd") and a search in .NET (like the tab Overzicht en export), a page of 50 from the server and the rows of the export.
/// "Uitgenodigd op" comes from CampaignMails (no migration). Only beheerders (the API). Read only.
/// </summary>
public sealed class CampaignParticipants
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly BookingService _booking;

    public CampaignParticipants(IDbContextFactory<AppDbContext> factory, BookingService booking)
    {
        _factory = factory;
        _booking = booking;
    }

    /// <summary>All rows of the selection, in the order of the screen (name, then user name).</summary>
    public async Task<List<ParticipantRow>> RowsAsync(Campaign c, string? filter, string? search, CancellationToken ct = default)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        var people = await db.CampaignPeople.AsNoTracking().Where(p => p.CampaignId == c.Id).ToListAsync(ct);
        var invited = (await db.CampaignMails.AsNoTracking()
                .Where(m => m.CampaignId == c.Id && m.Kind == CampaignMailKind.Invitation && m.State == ReminderState.Sent && m.SentUtc != null)
                .Select(m => new { m.PersonId, m.SentUtc }).ToListAsync(ct))
            .GroupBy(m => m.PersonId).ToDictionary(g => g.Key, g => g.Min(x => x.SentUtc));
        var ids = people.Select(p => p.ServiceId).Distinct().ToList();
        var names = (await db.Services.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name, s.Subtitle }).ToListAsync(ct))
            .ToDictionary(s => s.Id, s => ServiceNaming.Label(s.Name, s.Subtitle));
        var today = _booking.Today;
        var zone = _booking.Zone;
        var clean = CampaignFollowUp.CleanSearch(search);
        return people.Where(p => CampaignFollowUp.Matches(filter, c, p, today, zone))
            .OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.Username, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id)
            .Select(p => ParticipantTable.Row(p, names.GetValueOrDefault(p.ServiceId) ?? CampaignFollowUpTexts.DeletedService, invited.GetValueOrDefault(p.Id), zone, c.Status == CampaignStatus.Ended))
            .Where(r => CampaignFollowUp.Found(r, clean))
            .ToList();
    }

    public async Task<ParticipantPage> PageAsync(Campaign c, string? filter, string? search, int page, CancellationToken ct = default)
    {
        var rows = await RowsAsync(c, filter, search, ct);
        var pages = Math.Max(1, (rows.Count + CampaignFollowUp.PageSize - 1) / CampaignFollowUp.PageSize);
        var p = Math.Min(Math.Max(1, page), pages);
        return new ParticipantPage(rows.Count, p, rows.Skip((p - 1) * CampaignFollowUp.PageSize).Take(CampaignFollowUp.PageSize).ToList());
    }

    /// <summary>The participants without an appointment (waiting or invited), in total and per service: M and the weights of the outlook.</summary>
    public async Task<(int Total, Dictionary<int, int> PerService)> WithoutAppointmentAsync(int campaignId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var rows = await db.CampaignPeople.AsNoTracking()
            .Where(p => p.CampaignId == campaignId && (p.State == CampaignPersonState.Waiting || p.State == CampaignPersonState.Invited))
            .GroupBy(p => p.ServiceId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        return (rows.Sum(r => r.Count), rows.ToDictionary(r => r.Key, r => r.Count));
    }

    /// <summary>Whether the campaign has (had) participants at all: after the cleanup by the retention there are none.</summary>
    public async Task<bool> AnyAsync(int campaignId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.CampaignPeople.AsNoTracking().AnyAsync(p => p.CampaignId == campaignId);
    }
}
