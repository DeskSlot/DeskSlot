using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data.Campaigns;

public sealed record CampaignSaveResult(Campaign? Campaign, List<string> Errors, bool NotFound = false);

/// <summary>
/// The campaigns: as a concept, with their services. Only beheerders (the API).
/// Every change has an audit line with only the name and the changed fields; a concept can be deleted.
/// </summary>
public sealed class CampaignStore
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly BookingService _booking;
    private readonly TimeProvider _time;

    public CampaignStore(IDbContextFactory<AppDbContext> factory, BookingService booking, TimeProvider time)
    {
        _factory = factory;
        _booking = booking;
        _time = time;
    }

    public async Task<List<Campaign>> ListAsync()
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Campaigns.AsNoTracking().Include(c => c.Services).OrderByDescending(c => c.CreatedUtc).ThenByDescending(c => c.Id).ToListAsync();
    }

    public async Task<Campaign?> GetAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return await db.Campaigns.AsNoTracking().Include(c => c.Services).FirstOrDefaultAsync(c => c.Id == id);
    }

    /// <param name="id">Null: a new campaign.</param>
    public async Task<CampaignSaveResult> SaveAsync(int? id, CampaignInput input, string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var existing = id is int i ? await db.Campaigns.Include(c => c.Services).FirstOrDefaultAsync(c => c.Id == i) : null;
        if (id is not null && existing is null) return new(null, new(), NotFound: true);
        var usable = await _booking.GetCampaignServiceIdsAsync();
        var inOther = await ServicesInLiveCampaignsAsync(db, id ?? 0);
        // A stored start that lies in the past may stay (the campaign was made earlier); a new one may not.
        var startUnchanged = existing is not null && input.StartDate == existing.StartDate;
        // Existing services of the campaign stay usable when they lost their Soorten (the admin then removes them).
        var errors = CampaignRules.Validate(input, _booking.Today, usable, inOther, startUnchanged);
        if (existing is { Status: CampaignStatus.Ended }) return new(null, new() { CampaignSendTexts.EndedNoChanges });
        // While running the services and the start are fixed; the deadline not before today.
        if (existing is { Status: CampaignStatus.Running or CampaignStatus.Paused })
        {
            // The services of a running campaign stay usable for itself, even when they lost their Soorten since.
            errors.Remove(CampaignTexts.ServiceNotUsable);
            if (!startUnchanged || !existing.Services.Select(s => s.ServiceId).Order().SequenceEqual(input.ServiceIds.Distinct().Order()))
                errors.Insert(0, CampaignSendTexts.FixedWhileRunning);
            if (input.Deadline is { } dl && dl < _booking.Today) errors.Add(CampaignSendTexts.DeadlineInPast);
        }
        if (errors.Count > 0) return new(null, errors);

        var now = _time.GetUtcNow().UtcDateTime;
        var name = CampaignRules.CleanName(input.Name);
        var serviceIds = input.ServiceIds.Distinct().Order().ToList();
        var days = CampaignRules.FormatDays(input.SendDays);
        var window = input.SendFrom + "–" + input.SendUntil;
        if (existing is null)
        {
            var c = new Campaign
            {
                Name = name, StartDate = input.StartDate!.Value, Deadline = input.Deadline!.Value, PerSendDay = input.PerSendDay, SendDays = days,
                SendFrom = input.SendFrom, SendUntil = input.SendUntil, ReminderEveryDays = input.ReminderEveryDays, MaxReminders = input.MaxReminders,
                CreatedUtc = now, ModifiedUtc = now, Services = serviceIds.Select(s => new CampaignService { ServiceId = s }).ToList()
            };
            db.Campaigns.Add(c);
            Audit.Add(db, who, AuditEvents.CampaignCreated(name));
            await db.SaveChangesAsync();
            return new(c, new());
        }

        var before = existing.Services.Select(s => s.ServiceId).Order().ToList();
        var changes = new AuditChanges()
            .Set(AuditCampaignFields.Name, existing.Name, name)
            .Set(AuditCampaignFields.Start, D(existing.StartDate), D(input.StartDate!.Value))
            .Set(AuditCampaignFields.Deadline, D(existing.Deadline), D(input.Deadline!.Value))
            .Set(AuditCampaignFields.PerSendDay, existing.PerSendDay, input.PerSendDay)
            .Set(AuditCampaignFields.SendDays, existing.SendDays, days)
            .Set(AuditCampaignFields.Window, existing.SendFrom + "–" + existing.SendUntil, window)
            .Set(AuditCampaignFields.ReminderEvery, existing.ReminderEveryDays, input.ReminderEveryDays)
            .Set(AuditCampaignFields.MaxReminders, existing.MaxReminders, input.MaxReminders);
        if (!before.SequenceEqual(serviceIds)) changes.Change(AuditCampaignFields.Services, string.Join(", ", before), string.Join(", ", serviceIds));
        if (changes.Count == 0) return new(existing, new());
        existing.Name = name;
        existing.StartDate = input.StartDate.Value;
        existing.Deadline = input.Deadline.Value;
        existing.PerSendDay = input.PerSendDay;
        existing.SendDays = days;
        existing.SendFrom = input.SendFrom;
        existing.SendUntil = input.SendUntil;
        existing.ReminderEveryDays = input.ReminderEveryDays;
        existing.MaxReminders = input.MaxReminders;
        existing.ModifiedUtc = now;
        existing.Services.RemoveAll(s => !serviceIds.Contains(s.ServiceId));
        foreach (var s in serviceIds.Where(s => !before.Contains(s))) existing.Services.Add(new CampaignService { CampaignId = existing.Id, ServiceId = s });
        Audit.Add(db, who, AuditEvents.CampaignChanged(name, changes));
        await db.SaveChangesAsync();
        return new(existing, new());
    }

    /// <summary>Only a concept; null: deleted; otherwise the reason (not found or not a concept).</summary>
    public async Task<string?> DeleteAsync(int id, string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return CampaignTexts.NotFound;
        if (c.Status != CampaignStatus.Concept) return CampaignTexts.OnlyConcept;
        db.Campaigns.Remove(c);
        Audit.Add(db, who, AuditEvents.CampaignDeleted(c.Name));
        await db.SaveChangesAsync();
        return null;
    }

    /// <summary>What deleting an ended campaign removes. Null: the campaign does not exist.</summary>
    public async Task<EndedDeleteCheck?> CheckDeleteEndedAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var c = await db.Campaigns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return null;
        var reason = !CampaignRules.MayDeleteEnded(c.Status) ? CampaignTexts.OnlyEnded
            : await IsSendingAsync(db, id) ? CampaignTexts.StillSending : null;
        // Mails of this campaign made or sent today (the day of the app, the same day as
        // MailedToday of CampaignSender). After deleting, the rule "one mail per person per day" no longer sees them.
        var dayStart = TimeZoneInfo.ConvertTimeToUtc(_booking.Today.ToDateTime(TimeOnly.MinValue), _booking.Zone);
        var mailedToday = await db.CampaignMails.AnyAsync(m => m.CampaignId == id && (m.CreatedUtc >= dayStart || m.SentUtc >= dayStart));
        return new EndedDeleteCheck(c.Name, reason is null,
            await db.CampaignPeople.CountAsync(p => p.CampaignId == id), await db.CampaignMails.CountAsync(m => m.CampaignId == id), reason, mailedToday);
    }

    /// <summary>
    /// Deletes an ended campaign with its services, participants and mails in one transaction. The
    /// appointments stay (a participant only points to a reservation). Checks the status and the typed name again.
    /// </summary>
    public async Task<EndedDeleteResult> DeleteEndedAsync(int id, string? typedName, string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        await using var tx = await db.Database.BeginTransactionAsync();
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return new(EndedDeleteOutcome.NotFound, CampaignTexts.NotFound);
        if (!CampaignRules.MayDeleteEnded(c.Status)) return new(EndedDeleteOutcome.NotEnded, CampaignTexts.OnlyEnded);
        if (!CampaignRules.NameConfirmed(typedName, c.Name)) return new(EndedDeleteOutcome.WrongName, CampaignTexts.WrongName);
        // Like a service (Busy): the write lock first (a no-op update), then no mail of this
        // campaign may be claimed by the worker right now; a mail that only waits does not stop the deleting.
        await db.Campaigns.Where(x => x.Id == id).ExecuteUpdateAsync(u => u.SetProperty(x => x.ModifiedUtc, x => x.ModifiedUtc));
        if (await IsSendingAsync(db, id)) return new(EndedDeleteOutcome.Busy, CampaignTexts.StillSending);
        var mails = await db.CampaignMails.Where(m => m.CampaignId == id).ExecuteDeleteAsync();
        var people = await db.CampaignPeople.Where(p => p.CampaignId == id).ExecuteDeleteAsync();
        await db.CampaignServices.Where(s => s.CampaignId == id).ExecuteDeleteAsync();
        await db.Campaigns.Where(x => x.Id == id).ExecuteDeleteAsync();
        Audit.Add(db, who, AuditEvents.CampaignDeleted(c.Name, people, mails));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return new(EndedDeleteOutcome.Deleted, string.Format(ReportTexts.Culture, CampaignTexts.DeletedEnded, c.Name, people, mails), people, mails);
    }

    /// <summary>A mail of the campaign that the worker has claimed right now (<see cref="ServiceDeletion.IsBusy"/>).</summary>
    private async Task<bool> IsSendingAsync(AppDbContext db, int id)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        return await db.CampaignMails.AnyAsync(m => m.CampaignId == id && m.LockedUntilUtc != null && m.LockedUntilUtc > now);
    }

    /// <summary>The services in a campaign that runs or is paused (a service is in at most one, a).</summary>
    internal static async Task<HashSet<int>> ServicesInLiveCampaignsAsync(AppDbContext db, int exceptCampaign) =>
        (await db.CampaignServices.AsNoTracking()
            .Where(s => s.CampaignId != exceptCampaign && db.Campaigns.Any(c => c.Id == s.CampaignId && (c.Status == CampaignStatus.Running || c.Status == CampaignStatus.Paused)))
            .Select(s => s.ServiceId).ToListAsync()).ToHashSet();

    /// <summary>The texts of the tab Teksten (also while running; a change counts for the next mail). Null: not found.</summary>
    public async Task<(List<string> Errors, bool Changed)?> SaveTextsAsync(int id, CampaignTextsInput input, string who)
    {
        var clean = CampaignSendRules.Clean(input);
        var errors = CampaignSendRules.ValidateTexts(clean);
        await using var db = await _factory.CreateDbContextAsync();
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return null;
        if (c.Status == CampaignStatus.Ended) errors.Insert(0, CampaignSendTexts.EndedNoChanges);
        if (errors.Count > 0) return (errors, false);
        var changes = new AuditChanges().Set(AuditCampaignFields.Prefix, c.SubjectPrefix, clean.SubjectPrefix!)
            .Set(AuditCampaignFields.InvitationSubject, c.InvitationSubject, clean.InvitationSubject!)
            .Set(AuditCampaignFields.ReminderSubject, c.ReminderSubject, clean.ReminderSubject!);
        // The texts themselves never go into the audit log: only that they changed.
        if (c.InvitationText != clean.InvitationText) changes.Change(AuditCampaignFields.InvitationText, "", "");
        if (c.ReminderText != clean.ReminderText) changes.Change(AuditCampaignFields.ReminderText, "", "");
        if (changes.Count == 0) return (new(), false);
        c.SubjectPrefix = clean.SubjectPrefix!;
        c.InvitationSubject = clean.InvitationSubject!;
        c.InvitationText = clean.InvitationText!;
        c.ReminderSubject = clean.ReminderSubject!;
        c.ReminderText = clean.ReminderText!;
        c.ModifiedUtc = _time.GetUtcNow().UtcDateTime;
        Audit.Add(db, who, AuditEvents.CampaignChanged(c.Name, changes));
        await db.SaveChangesAsync();
        return (new(), true);
    }

    /// <summary>Pause, resume or end by an admin; null: done, otherwise the reason.</summary>
    public Task<string?> PauseAsync(int id, string who) => ChangeStatusAsync(id, who, c =>
    {
        if (c.Status != CampaignStatus.Running) return CampaignSendTexts.NotRunning;
        c.Status = CampaignStatus.Paused;
        c.PausedUtc = _time.GetUtcNow().UtcDateTime;
        c.PauseReason = CampaignPauseReasons.Admin;
        return null;
    }, AuditEvents.CampaignPaused);

    public Task<string?> ResumeAsync(int id, string who) => ChangeStatusAsync(id, who, c =>
    {
        if (c.Status != CampaignStatus.Paused) return CampaignSendTexts.NotPaused;
        c.Status = CampaignStatus.Running;
        c.PausedUtc = null;
        c.PauseReason = null;
        return null;
    }, AuditEvents.CampaignResumed);

    public Task<string?> EndAsync(int id, string who) => ChangeStatusAsync(id, who, c =>
    {
        if (c.Status == CampaignStatus.Ended) return CampaignSendTexts.AlreadyEnded;
        if (c.Status == CampaignStatus.Concept) return CampaignSendTexts.NotRunning;
        c.Status = CampaignStatus.Ended;
        c.EndedUtc = _time.GetUtcNow().UtcDateTime;
        c.PauseReason = null;
        return null;
    }, name => AuditEvents.CampaignEnded(name, false));

    private async Task<string?> ChangeStatusAsync(int id, string who, Func<Campaign, string?> change, Func<string, AuditEvent> audit)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var c = await db.Campaigns.FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return CampaignTexts.NotFound;
        if (change(c) is { } error) return error;
        c.ModifiedUtc = _time.GetUtcNow().UtcDateTime;
        Audit.Add(db, who, audit(c.Name));
        await db.SaveChangesAsync();
        return null;
    }

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>What deleting an ended campaign removes.</summary>
/// <summary>Reason: why it is not allowed (not ended, or a mail is being sent right now); null when allowed.</summary>
public sealed record EndedDeleteCheck(string Name, bool Allowed, int People, int Mails, string? Reason = null, bool MailedToday = false);

public enum EndedDeleteOutcome { Deleted, NotFound, NotEnded, WrongName, Busy }

public sealed record EndedDeleteResult(EndedDeleteOutcome Outcome, string Message, int People = 0, int Mails = 0);
