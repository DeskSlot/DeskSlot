using System.Globalization;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;

namespace DeskSlot.Data;

/// <summary>A service with its number of future appointments, its access rules and its Soorten for TOPdesk.</summary>
public record ServiceRow(Service Service, int FutureReservations, List<ServiceAccessRule> Rules, List<ServiceAssetType> AssetTypes);

/// <summary>
/// Services (tiles) are archived (Active = false); an archived service without future reservations can be deleted
/// (BookingService.DeleteServiceAsync). "Future" is FutureReservations, here and there.
/// </summary>
public class ServiceCatalog
{
    private readonly IDbContextFactory<AppDbContext> _factory;
    private readonly TimeProvider _time;

    public ServiceCatalog(IDbContextFactory<AppDbContext> factory, TimeProvider time)
    {
        _factory = factory;
        _time = time;
    }

    public async Task<List<ServiceRow>> ListAllAsync()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        await using var db = await _factory.CreateDbContextAsync();
        var services = await db.Services.AsNoTracking().OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var counts = await db.Reservations
            .Where(FutureReservations.Of(now))
            .GroupBy(r => r.ServiceId)
            .Select(g => new { ServiceId = g.Key, N = g.Count() })
            .ToListAsync();
        var rules = await db.ServiceAccessRules.AsNoTracking().Include(r => r.Conditions).ToListAsync();
        var types = await db.ServiceAssetTypes.AsNoTracking().ToListAsync();
        return services.Select(s => new ServiceRow(s, counts.FirstOrDefault(c => c.ServiceId == s.Id)?.N ?? 0, Own(rules, s.Id), OwnTypes(types, s.Id))).ToList();
    }

    /// <summary>The rules of one service in a fixed order (kind, then number; conditions by number).</summary>
    private static List<ServiceAccessRule> Own(IEnumerable<ServiceAccessRule> rules, int serviceId) =>
        rules.Where(r => r.ServiceId == serviceId).OrderBy(r => r.Kind).ThenBy(r => r.SortOrder).ThenBy(r => r.Id)
            .Select(r => { r.Conditions = r.Conditions.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToList(); return r; }).ToList();

    /// <summary>The Soorten of one service in their order.</summary>
    private static List<ServiceAssetType> OwnTypes(IEnumerable<ServiceAssetType> types, int serviceId) =>
        types.Where(t => t.ServiceId == serviceId).OrderBy(t => t.SortOrder).ThenBy(t => t.Id).ToList();

    public async Task<List<ServiceAssetType>> GetAssetTypesAsync(int serviceId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return OwnTypes(await db.ServiceAssetTypes.AsNoTracking().Where(t => t.ServiceId == serviceId).ToListAsync(), serviceId);
    }

    public async Task<List<ServiceAccessRule>> GetRulesAsync(int serviceId)
    {
        await using var db = await _factory.CreateDbContextAsync();
        return Own(await db.ServiceAccessRules.AsNoTracking().Include(r => r.Conditions).Where(r => r.ServiceId == serviceId).ToListAsync(), serviceId);
    }

    /// <summary>
    /// A new, unsaved service with the settings of an existing one (also an inactive one), for the "new service" form.
    /// Not active and without visibility dates, so users never see it before an admin has checked it. The access rules
    /// and "without access: hide or show" come along, and the Soorten with "Ook tonen als een gecombineerde dienst
    /// past"; they are saved with the new service.
    /// </summary>
    public async Task<(Service Service, List<ServiceAccessRule> Rules, List<ServiceAssetType> AssetTypes)?> PrepareCopyAsync(int id)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var all = await db.Services.AsNoTracking().ToListAsync();
        var source = all.FirstOrDefault(s => s.Id == id);
        if (source is null) return null;
        var rules = Own(await db.ServiceAccessRules.AsNoTracking().Include(r => r.Conditions).Where(r => r.ServiceId == id).ToListAsync(), id);
        var types = OwnTypes(await db.ServiceAssetTypes.AsNoTracking().Where(t => t.ServiceId == id).ToListAsync(), id);
        return (new Service
        {
            Name = ServiceNaming.CopyName(source.Name, n => all.Any(s => ServiceNaming.SameIdentity(s.Name, s.Subtitle, n, source.Subtitle))),
            Subtitle = source.Subtitle,
            Icon = source.Icon,
            Description = source.Description,
            Instructions = source.Instructions,
            AppointmentText = source.AppointmentText,
            SlotMinutes = source.SlotMinutes,
            ChangeDeadlineHours = source.ChangeDeadlineHours,
            ReminderDays = source.ReminderDays,
            ShowWhenCombined = source.ShowWhenCombined,
            VisibleFrom = null,
            VisibleUntil = null,
            Active = false,
            ShowWithoutAccess = source.ShowWithoutAccess
        }, rules, types);
    }

    /// <summary>
    /// Creates (Id = 0) or updates a service. Returns the saved service or an error code:
    /// NotFound, DuplicateName (same name and subtitle as another active service), DuplicateNameInactive (only a
    /// service that is not active has them) or CopySourceNotFound.
    /// copiedFromId only marks the audit line of a new service as a copy.
    /// rules and showWithoutAccess: null = unchanged (a new service: none, hide). Already checked and cleaned
    /// (AccessRuleValidator); the old rules are replaced in the same save, with one audit line when something changed.
    /// assetTypes: null = unchanged (a new service: none); already checked (TopdeskRules.ValidateAssetTypes).
    /// They are replaced in the same save, with one audit line (with ShowWhenCombined) when something changed.
    /// </summary>
    public async Task<(Service? Service, string? Error)> SaveAsync(Service input, string who, int? copiedFromId = null,
        List<ServiceAccessRule>? rules = null, bool? showWithoutAccess = null, List<ServiceAssetType>? assetTypes = null)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var isNew = input.Id == 0;
        Service? source = null;
        if (isNew && copiedFromId is int sourceId)
        {
            source = await db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.Id == sourceId);
            if (source is null) return (null, "CopySourceNotFound");
        }

        Service target;
        Service? before = null;
        if (isNew)
        {
            target = new Service { SortOrder = (await db.Services.MaxAsync(s => (int?)s.SortOrder) ?? 0) + 1 };
        }
        else
        {
            var existing = await db.Services.FindAsync(input.Id);
            if (existing is null) return (null, "NotFound");
            target = existing;
            before = Clone(existing);
        }

        // Only checked when name or subtitle changes, so existing duplicates stay editable.
        var identityChanged = before is null || !ServiceNaming.SameIdentity(before.Name, before.Subtitle, input.Name, input.Subtitle);
        if (identityChanged)
        {
            var others = await db.Services.AsNoTracking().Where(s => s.Id != input.Id).Select(s => new { s.Name, s.Subtitle, s.Active }).ToListAsync();
            var same = others.Where(o => ServiceNaming.SameIdentity(o.Name, o.Subtitle, input.Name, input.Subtitle)).ToList();
            if (same.Count > 0) return (null, same.Any(o => o.Active) ? "DuplicateName" : "DuplicateNameInactive");
        }
        if (isNew) db.Services.Add(target);

        target.Name = input.Name;
        target.Subtitle = input.Subtitle;
        target.Icon = input.Icon;
        target.Description = input.Description;
        target.Instructions = input.Instructions;
        target.AppointmentText = input.AppointmentText;
        target.SlotMinutes = input.SlotMinutes;
        target.VisibleFrom = input.VisibleFrom;
        target.VisibleUntil = input.VisibleUntil;
        target.ChangeDeadlineHours = input.ChangeDeadlineHours;
        target.ReminderDays = input.ReminderDays;
        target.Active = input.Active;
        var combinedBefore = before?.ShowWhenCombined ?? false;
        target.ShowWhenCombined = input.ShowWhenCombined;
        var showBefore = before?.ShowWithoutAccess ?? false;
        target.ShowWithoutAccess = showWithoutAccess ?? (isNew ? input.ShowWithoutAccess : showBefore);
        var rulesBefore = isNew ? new List<ServiceAccessRule>()
            : Own(await db.ServiceAccessRules.Include(r => r.Conditions).Where(r => r.ServiceId == target.Id).ToListAsync(), target.Id);

        var label = ServiceNaming.Label(target.Name, target.Subtitle);
        if (before is null)
        {
            if (source is null) Audit.Add(db, who, AuditEvents.ServiceCreated(label, target.Active, target.VisibleFrom, target.VisibleUntil));
            else Audit.Add(db, who, AuditEvents.ServiceCopied(label, target.Active, target.VisibleFrom, target.VisibleUntil, source.Name, source.Id));
        }
        else
        {
            var activeChanged = before.Active != target.Active;
            before.Active = target.Active;
            // "changed" for any other field, and also for a save without changes (as before).
            if (!activeChanged || !SameSettings(before, target)) Audit.Add(db, who, AuditEvents.ServiceChanged(label, target.Active, target.VisibleFrom, target.VisibleUntil));
            var texts = new List<string>();
            if (before.Instructions != target.Instructions) texts.Add(AuditServiceTexts.Instructions);
            if (before.AppointmentText != target.AppointmentText) texts.Add(AuditServiceTexts.AppointmentText);
            if (texts.Count > 0)
                Audit.Add(db, who, AuditEvents.ServiceTextsChanged(label, texts));
            if (activeChanged && !target.Active)
            {
                var now = _time.GetUtcNow().UtcDateTime;
                var future = await db.Reservations.CountAsync(FutureReservations.Of(target.Id, now));
                Audit.Add(db, who, AuditEvents.ServiceArchived(label, future));
            }
            else if (activeChanged)
            {
                Audit.Add(db, who, AuditEvents.ServiceRestored(label));
            }
        }
        // One transaction: a new service is saved first, because its rules need its id.
        await using var tx = await db.Database.BeginTransactionAsync();
        if (isNew) await db.SaveChangesAsync();
        if (rules is not null)
        {
            db.ServiceAccessRules.RemoveRange(rulesBefore);
            foreach (var r in rules)
                db.ServiceAccessRules.Add(new ServiceAccessRule
                {
                    Kind = r.Kind, SortOrder = r.SortOrder, ServiceId = target.Id,
                    Conditions = r.Conditions.Select(c => new ServiceAccessCondition { SortOrder = c.SortOrder, Attribute = c.Attribute, Operator = c.Operator, Values = c.Values.ToList() }).ToList()
                });
        }
        var typesBefore = isNew ? new List<ServiceAssetType>()
            : OwnTypes(await db.ServiceAssetTypes.Where(t => t.ServiceId == target.Id).ToListAsync(), target.Id);
        var typesAfter = typesBefore;
        if (assetTypes is not null)
        {
            db.ServiceAssetTypes.RemoveRange(typesBefore);
            typesAfter = assetTypes.Select((t, i) => new ServiceAssetType
            {
                ServiceId = target.Id, SortOrder = i + 1, TemplateId = t.TemplateId, TemplateName = t.TemplateName,
                PurchasedFrom = t.PurchasedFrom, PurchasedUntil = t.PurchasedUntil
            }).ToList();
            db.ServiceAssetTypes.AddRange(typesAfter);
        }
        // A new service only when it has Soorten (the check box alone says nothing yet).
        if ((!isNew || typesAfter.Count > 0) && TypesText(typesBefore, combinedBefore) != TypesText(typesAfter, target.ShowWhenCombined))
            Audit.Add(db, who, AuditEvents.ServiceAssetTypesChanged(label, typesBefore, combinedBefore, typesAfter, target.ShowWhenCombined));
        var rulesAfter = rules ?? rulesBefore;
        if (AccessText(rulesBefore, showBefore) != AccessText(rulesAfter, target.ShowWithoutAccess))
            Audit.Add(db, who, AuditEvents.ServiceAccessChanged(label, rulesBefore, showBefore, rulesAfter, target.ShowWithoutAccess));
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return (target, null);
    }

    /// <summary>The rules as plain text for the audit line, with "without access: hide or show".</summary>
    // Only to see whether the access changed (the same text as the audit line shows); not stored.
    private static string AccessText(IReadOnlyList<ServiceAccessRule> rules, bool show) => AccessSummary.Describe(rules) + "|" + show;

    // Only to see whether the Soorten changed; not stored.
    private static string TypesText(IReadOnlyList<ServiceAssetType> types, bool show) =>
        string.Join(";", types.OrderBy(t => t.SortOrder).Select(t => $"{t.TemplateId.ToLowerInvariant()}|{t.TemplateName}|{t.PurchasedFrom}|{t.PurchasedUntil}")) + "|" + show;

    private static Service Clone(Service s) => new()
    {
        Id = s.Id, Name = s.Name, Subtitle = s.Subtitle, Icon = s.Icon, Description = s.Description, Instructions = s.Instructions,
        AppointmentText = s.AppointmentText,
        SlotMinutes = s.SlotMinutes, VisibleFrom = s.VisibleFrom, VisibleUntil = s.VisibleUntil, ChangeDeadlineHours = s.ChangeDeadlineHours,
        ReminderDays = s.ReminderDays, Active = s.Active, SortOrder = s.SortOrder,
        ShowWithoutAccess = s.ShowWithoutAccess, ShowWhenCombined = s.ShowWhenCombined
    };

    private static bool SameSettings(Service a, Service b) =>
        a.Name == b.Name && a.Subtitle == b.Subtitle && a.Icon == b.Icon && a.Description == b.Description
        && a.Instructions == b.Instructions && a.AppointmentText == b.AppointmentText && a.SlotMinutes == b.SlotMinutes && a.VisibleFrom == b.VisibleFrom
        && a.VisibleUntil == b.VisibleUntil && a.ChangeDeadlineHours == b.ChangeDeadlineHours && a.ReminderDays == b.ReminderDays
        && a.Active == b.Active;

    /// <summary>Sets the tile order; services not in the list go to the end.</summary>
    public async Task ReorderAsync(IList<int> orderedIds, string who)
    {
        await using var db = await _factory.CreateDbContextAsync();
        var all = await db.Services.OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToListAsync();
        var order = orderedIds.Where(id => all.Any(s => s.Id == id)).Distinct().ToList();
        order.AddRange(all.Select(s => s.Id).Where(id => !order.Contains(id)));
        for (var i = 0; i < order.Count; i++) all.First(s => s.Id == order[i]).SortOrder = i + 1;
        Audit.Add(db, who, AuditEvents.ServiceOrderChanged(order));
        await db.SaveChangesAsync();
    }
}
