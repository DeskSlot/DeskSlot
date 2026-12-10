using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using DeskSlot.Core;
using DeskSlot.Data.Topdesk;

namespace DeskSlot.Data.Campaigns;

public enum PreviewStatus { Running, Done, Failed }

/// <summary>
/// Preview: the tab Voorbeeld. Start: Starten (the selection again, then only the invited are stored). Search:
/// "Nieuwe deelnemers zoeken" (who would now be invited and is not yet a participant). Add: Toevoegen
/// (the selection again, then only who is still new and fits is added).
/// </summary>
public enum PreviewMode { Preview, Start, Search, Add }

/// <summary>The state of one preview: while it runs the pages read, then the result (or a reason).</summary>
public sealed class PreviewState
{
    public required int CampaignId { get; init; }
    public required string CampaignName { get; init; }
    public required DateTime StartedUtc { get; init; }
    public PreviewStatus Status { get; set; } = PreviewStatus.Running;
    public int Pages { get; set; }
    public DateTime? DoneUtc { get; set; }
    public string? Error { get; set; }
    public CampaignSelectionResult? Result { get; set; }
    public (int Days, DateOnly? Last) Forecast { get; set; }
    public int PerSendDay { get; init; }
    public DateOnly Deadline { get; init; }
    public IReadOnlyDictionary<int, string> ServiceNames { get; init; } = new Dictionary<int, string>();
    public PreviewMode Mode { get; init; }
    /// <summary>This run is Starten (the selection again, then only the invited are stored).</summary>
    public bool Start => Mode == PreviewMode.Start;
    /// <summary>After Starten: the number of participants stored (null: not started, see Error).</summary>
    public int? Started { get; set; }
    /// <summary>Search: who would now be invited and is not yet a participant (by TOPdesk id and user name).</summary>
    public IReadOnlyList<CampaignCandidate> NewPeople { get; set; } = Array.Empty<CampaignCandidate>();
    /// <summary>Search and Add: participants who dropped out earlier and fit again (never added again).</summary>
    public int PreviouslyDropped { get; set; }
    /// <summary>After Toevoegen: the number of participants added (null: not added, see Error).</summary>
    public int? Added { get; set; }
    /// <summary>The outlook (Preview and Search): about how many appointments still fit, and the invited without an appointment.</summary>
    public int? Room { get; set; }
    public int RoomWaiting { get; set; }
}

/// <summary>
/// The preview of a campaign: reads the population from TOPdesk and makes the
/// selection in the background, at most one at a time in the whole app. The result stays at most 10 minutes in memory,
/// only for the admin who asked for it, and is never stored. One audit line with only numbers.
/// </summary>
public sealed class CampaignPreviews
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromMinutes(10);

    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly BookingService _booking;
    private readonly TopdeskSettings _topdesk;
    private readonly CalendarSettings _calendar;
    private readonly TimeProvider _time;
    private readonly ILogger<CampaignPreviews> _log;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<string, PreviewState> _byAdmin = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    public CampaignPreviews(IDbContextFactory<AppDbContext> factory, BookingService booking, TopdeskSettings topdesk, CalendarSettings calendar,
        TimeProvider time, ILogger<CampaignPreviews> log)
    {
        _factory = factory;
        _booking = booking;
        _topdesk = topdesk;
        _calendar = calendar;
        _time = time;
        _log = log;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// Starts a preview; null when it runs, otherwise the reason (busy, no TOPdesk, no test, no campaign).
    /// <paramref name="requireTest"/> false: only for the made-up TOPdesk of Development.
    /// </summary>
    public async Task<string?> StartAsync(string adminKey, int campaignId, string who, IAssetPopulation source, bool requireTest, PreviewMode mode = PreviewMode.Preview)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var campaign = await db.Campaigns.AsNoTracking().Include(c => c.Services).FirstOrDefaultAsync(c => c.Id == campaignId);
        if (campaign is null) return CampaignTexts.NotFound;
        if (requireTest)
        {
            var state = await _topdesk.GetAsync();
            if (await _topdesk.GetConnectionAsync() is null) return CampaignTexts.PreviewNotConfigured;
            var tested = await _topdesk.TestedAsync();
            if (tested is null || !string.Equals(tested.Address, state.Options.Address, StringComparison.OrdinalIgnoreCase)) return CampaignTexts.PreviewNeedsTest;
        }
        if (!await _one.WaitAsync(0)) return CampaignTexts.PreviewBusy;
        var names = await db.Services.AsNoTracking().ToDictionaryAsync(s => s.Id, s => ServiceNaming.Label(s.Name, s.Subtitle));
        var preview = new PreviewState
        {
            CampaignId = campaignId, CampaignName = campaign.Name, StartedUtc = Now, PerSendDay = campaign.PerSendDay, Deadline = campaign.Deadline,
            ServiceNames = names, Mode = mode
        };
        lock (_lock) { Clean(); _byAdmin[adminKey] = preview; }
        _ = Task.Run(async () =>
        {
            try { await RunAsync(campaign, preview, who, source); }
            catch (Exception e)
            {
                _log.LogError(e, "Het voorbeeld van een campagne is mislukt.");
                preview.Error = string.Format(System.Globalization.CultureInfo.InvariantCulture, CampaignTexts.PreviewFailed, "fout");
                preview.Status = PreviewStatus.Failed;
            }
            finally { preview.DoneUtc = Now; _one.Release(); }
        });
        return null;
    }

    private async Task RunAsync(Campaign campaign, PreviewState preview, string who, IAssetPopulation source)
    {
        var filter = await _topdesk.GetFilterAsync();
        var calendar = await _calendar.GetAsync();
        var campaignServices = campaign.Services.Select(s => s.ServiceId).ToHashSet();
        var context = await _booking.GetSelectionContextAsync(campaignServices, filter, calendar.AllowedDomains);
        var templates = context.Types.Select(t => t.TemplateId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var progress = new Progress<int>(p => preview.Pages = p);
        var read = await source.ReadAsync(new PopulationQuery(templates, filter.DateField, filter.OrganizationField, filter.DepartmentField), progress, CancellationToken.None);
        if (!read.Ok)
        {
            preview.Error = string.Format(System.Globalization.CultureInfo.InvariantCulture, CampaignTexts.PreviewFailed, read.Code);
            preview.Status = PreviewStatus.Failed;
            return;
        }
        var result = CampaignSelection.Select(context, read.Persons, read.Assets);
        var invited = result.Candidates.Count(c => c.Reason == CampaignReason.Invited);
        preview.Forecast = CampaignRules.Forecast(invited, campaign.StartDate, _booking.Today, CampaignRules.ParseDays(campaign.SendDays), campaign.PerSendDay, _booking.ClosedDates);
        preview.Result = result;
        if (preview.Mode is PreviewMode.Search or PreviewMode.Add)
        {
            await RunNewPeopleAsync(campaign, preview, result, who);
            return;
        }
        if (preview.Start)
        {
            // Only the invited are kept; a later mail checks each one again.
            preview.Error = await StoreParticipantsAsync(campaign.Id, result, who);
            if (preview.Error is null) preview.Started = invited;
            preview.Status = preview.Error is null ? PreviewStatus.Done : PreviewStatus.Failed;
            return;
        }
        var perService = result.Candidates.Where(c => c.Reason == CampaignReason.Invited && c.ServiceId is not null)
            .GroupBy(c => c.ServiceId!.Value).ToDictionary(g => g.Key, g => g.Count());
        preview.Room = await _booking.GetCampaignRoomAsync(campaign.Deadline, perService);
        preview.RoomWaiting = invited;
        preview.Status = PreviewStatus.Done;
        await using var db = await _factory.CreateDbContextAsync();
        Audit.Add(db, who, AuditEvents.CampaignPreviewed(campaign.Name, result.PersonsRead, invited, result.Candidates.Count - invited));
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Nieuwe deelnemers zoeken (Search) and Toevoegen (Add): who of the invited of this selection is
    /// not yet a participant (<see cref="CampaignFollowUp.NewPeople"/>). Search keeps them in memory with the outlook;
    /// Add stores them as Waiting in one transaction, checked again against the participants and the campaign.
    /// </summary>
    private async Task RunNewPeopleAsync(Campaign campaign, PreviewState preview, CampaignSelectionResult result, string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        if (preview.Mode == PreviewMode.Add)
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == campaign.Id);
            preview.Error = c is null ? CampaignTexts.NotFound
                : c.Status is not (CampaignStatus.Running or CampaignStatus.Paused) ? CampaignFollowUpTexts.SearchNotLive
                : c.Deadline < _booking.Today ? CampaignFollowUpTexts.SearchDeadlinePassed : null;
            if (preview.Error is null)
            {
                var existing = await db.CampaignPeople.Where(p => p.CampaignId == campaign.Id).ToListAsync();
                var (fresh, dropped) = CampaignFollowUp.NewPeople(result.Candidates, existing);
                preview.PreviouslyDropped = dropped;
                if (fresh.Count == 0) preview.Error = CampaignFollowUpTexts.AddNobody;
                else
                {
                    var now = Now;
                    foreach (var x in fresh)
                        db.CampaignPeople.Add(new CampaignPerson
                        {
                            CampaignId = campaign.Id, TopdeskId = x.PersonId, Username = x.Username, UsernameKey = x.Username.Trim().ToLowerInvariant(),
                            DisplayName = x.Name, Email = x.Email.Trim().ToLowerInvariant(), ServiceId = x.ServiceId!.Value,
                            Assets = BookedAssets.Serialize(x.Assets.Select(a => new BookedAsset(a.TemplateName, a.Name))),
                            State = CampaignPersonState.Waiting, AddedUtc = now, UpdatedUtc = now
                        });
                    c!.ModifiedUtc = now;
                    Audit.Add(db, who, AuditEvents.CampaignPeopleAdded(c.Name, result.PersonsRead, fresh.Count, dropped));
                    await db.SaveChangesAsync();
                    await tx.CommitAsync();
                    preview.Added = fresh.Count;
                }
            }
            preview.Status = preview.Error is null ? PreviewStatus.Done : PreviewStatus.Failed;
            return;
        }
        var current = await db.CampaignPeople.AsNoTracking().Where(p => p.CampaignId == campaign.Id).ToListAsync();
        var (found, previously) = CampaignFollowUp.NewPeople(result.Candidates, current);
        preview.NewPeople = found;
        preview.PreviouslyDropped = previously;
        // The outlook: the participants still without an appointment plus the new ones, weighted per service.
        var perService = current.Where(CampaignFollowUp.WithoutAppointment).Select(p => p.ServiceId).Concat(found.Select(f => f.ServiceId!.Value))
            .GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        preview.RoomWaiting = perService.Values.Sum();
        preview.Room = await _booking.GetCampaignRoomAsync(campaign.Deadline, perService);
        preview.Status = PreviewStatus.Done;
        Audit.Add(db, who, AuditEvents.CampaignNewSearched(campaign.Name, result.PersonsRead, found.Count, previously));
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Starts the campaign with the invited of this selection, in one transaction: the campaign must still be a concept,
    /// and no running campaign may have one of its services. Null: started; otherwise the reason.
    /// </summary>
    private async Task<string?> StoreParticipantsAsync(int campaignId, CampaignSelectionResult result, string who)
    {
        var invited = result.Candidates.Where(c => c.Reason == CampaignReason.Invited && c.ServiceId is not null).ToList();
        if (invited.Count == 0) return CampaignSendTexts.StartNobody;
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await db.Campaigns.Include(x => x.Services).FirstOrDefaultAsync(x => x.Id == campaignId);
        if (c is null) return CampaignTexts.NotFound;
        if (c.Status != CampaignStatus.Concept) return CampaignSendTexts.StartNotConcept;
        var live = await CampaignStore.ServicesInLiveCampaignsAsync(db, campaignId);
        if (c.Services.Any(s => live.Contains(s.ServiceId))) return CampaignTexts.ServiceInOther;
        var now = Now;
        foreach (var x in invited.GroupBy(x => x.PersonId, StringComparer.OrdinalIgnoreCase).Select(g => g.First()))
            db.CampaignPeople.Add(new CampaignPerson
            {
                CampaignId = c.Id, TopdeskId = x.PersonId, Username = x.Username, UsernameKey = x.Username.Trim().ToLowerInvariant(), DisplayName = x.Name,
                Email = x.Email.Trim().ToLowerInvariant(), ServiceId = x.ServiceId!.Value,
                Assets = BookedAssets.Serialize(x.Assets.Select(a => new BookedAsset(a.TemplateName, a.Name))),
                State = CampaignPersonState.Waiting, AddedUtc = now, UpdatedUtc = now
            });
        c.Status = CampaignStatus.Running;
        c.StartedUtc = now;
        c.ModifiedUtc = now;
        Audit.Add(db, who, AuditEvents.CampaignStarted(c.Name, result.PersonsRead, invited.Count));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    /// <summary>The preview of this admin for this campaign, if it is still kept.</summary>
    public PreviewState? Get(string adminKey, int campaignId)
    {
        lock (_lock)
        {
            Clean();
            return _byAdmin.TryGetValue(adminKey, out var p) && p.CampaignId == campaignId ? p : null;
        }
    }

    private void Clean()
    {
        var now = Now;
        foreach (var key in _byAdmin.Where(x => x.Value.DoneUtc is { } d && now - d > KeepFor).Select(x => x.Key).ToList()) _byAdmin.Remove(key);
    }
}
