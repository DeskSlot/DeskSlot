using System.Globalization;
using DeskSlot.Core;

namespace DeskSlot.Web;

public record ServiceDto(int? Id, string? Name, string? Subtitle, string? Icon, string? Description, string? Instructions,
    int SlotMinutes, string? VisibleFrom, string? VisibleUntil, int ChangeDeadlineHours, int ReminderDays, bool Active,
    int? CopiedFromId = null,
    bool? ShowWithoutAccess = null, AccessDto? Access = null, bool ConfirmImpact = false, string? AppointmentText = null,
    List<AssetTypeDto>? AssetTypes = null, bool ShowWhenCombined = false);

/// <summary>A Soort of a service for the TOPdesk filter: the template, its name, and the purchase dates (yyyy-MM-dd). Null list in a request = unchanged.</summary>
public record AssetTypeDto(string? TemplateId, string? TemplateName, string? PurchasedFrom, string? PurchasedUntil);

/// <summary>Access rules of a service. Null in a request = unchanged.</summary>
public record AccessDto(List<AccessRuleDto>? Allow, List<AccessRuleDto>? Exclude);
public record AccessRuleDto(List<AccessConditionDto>? Conditions);
public record AccessConditionDto(string? Attribute, string? Operator, List<string>? Values);

public record OrderRequest(List<int>? Ids);

public static class ServiceMapper
{
    public static (Service Service, List<string> Errors) Parse(ServiceDto d, int id)
    {
        var errors = new List<string>();
        var s = new Service
        {
            Id = id,
            Name = (d.Name ?? "").Trim(),
            Subtitle = (d.Subtitle ?? "").Trim(),
            Icon = d.Icon ?? "",
            Description = (d.Description ?? "").Trim(),
            // Edited text: cleaned when saving and again when shown.
            Instructions = RichText.Clean(d.Instructions),
            AppointmentText = RichText.Clean(d.AppointmentText),
            SlotMinutes = d.SlotMinutes,
            ChangeDeadlineHours = d.ChangeDeadlineHours,
            ReminderDays = d.ReminderDays,
            Active = d.Active,
            ShowWithoutAccess = d.ShowWithoutAccess ?? false,
            ShowWhenCombined = d.ShowWhenCombined,
            VisibleFrom = ParseDate(d.VisibleFrom, "zichtbaar van", errors),
            VisibleUntil = ParseDate(d.VisibleUntil, "zichtbaar tot", errors)
        };
        errors.AddRange(ServiceValidator.Validate(s));
        return (s, errors);
    }

    /// <summary>The Soorten from the API, checked (TopdeskRules.ValidateAssetTypes); null when the request has none.</summary>
    public static (List<ServiceAssetType>? Types, List<string> Errors) ParseAssetTypes(List<AssetTypeDto>? dto)
    {
        if (dto is null) return (null, new());
        var errors = new List<string>();
        var types = new List<ServiceAssetType>();
        foreach (var t in dto)
        {
            if (t is null) continue;
            DateOnly? Date(string? text)
            {
                if (string.IsNullOrWhiteSpace(text)) return null;
                if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
                errors.Add(TopdeskTexts.TypeDateInvalid);
                return null;
            }
            var from = Date(t.PurchasedFrom);
            var until = Date(t.PurchasedUntil);
            if (until is null && string.IsNullOrWhiteSpace(t.PurchasedUntil)) errors.Add(TopdeskTexts.TypeUntilMissing);
            types.Add(new ServiceAssetType
            {
                TemplateId = (t.TemplateId ?? "").Trim(), TemplateName = (t.TemplateName ?? "").Trim(),
                PurchasedFrom = from, PurchasedUntil = until ?? DateOnly.MinValue
            });
        }
        errors.AddRange(TopdeskRules.ValidateAssetTypes(types));
        return (types, errors.Distinct().ToList());
    }

    public static object AssetTypesToDto(IEnumerable<ServiceAssetType> types) => types.OrderBy(t => t.SortOrder).Select(t => new
    {
        templateId = t.TemplateId, templateName = t.TemplateName,
        purchasedFrom = t.PurchasedFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        purchasedUntil = t.PurchasedUntil.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
    }).ToList();

    /// <summary>The rules from the API, checked and cleaned (AccessRuleValidator); null when the request has none.</summary>
    public static (List<ServiceAccessRule>? Rules, List<string> Errors) ParseAccess(AccessDto? dto)
    {
        if (dto is null) return (null, new());
        var errors = new List<string>();
        var input = new List<ServiceAccessRule>();
        void Add(List<AccessRuleDto>? list, AccessRuleKind kind)
        {
            foreach (var r in list ?? new())
                input.Add(new ServiceAccessRule
                {
                    Kind = kind,
                    Conditions = (r?.Conditions ?? new()).Select(c =>
                    {
                        if (!AccessOperators.TryParse(c?.Operator, out var op)) errors.Add(ServiceAccessTexts.UnknownOperator);
                        return new ServiceAccessCondition { Attribute = c?.Attribute ?? "", Operator = op, Values = c?.Values ?? new() };
                    }).ToList()
                });
        }
        Add(dto.Allow, AccessRuleKind.Allow);
        Add(dto.Exclude, AccessRuleKind.Exclude);
        var (rules, more) = AccessRuleValidator.Clean(input);
        errors.AddRange(more);
        return (rules, errors.Distinct().ToList());
    }

    public static object AccessToDto(IEnumerable<ServiceAccessRule> rules)
    {
        object Rules(AccessRuleKind kind) => rules.Where(r => r.Kind == kind).OrderBy(r => r.SortOrder).Select(r => new
        {
            conditions = r.Conditions.OrderBy(c => c.SortOrder).Select(c => new { attribute = c.Attribute, @operator = AccessOperators.Key(c.Operator), values = c.Values })
        }).ToList();
        return new { allow = Rules(AccessRuleKind.Allow), exclude = Rules(AccessRuleKind.Exclude) };
    }

    private static DateOnly? ParseDate(string? text, string label, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return d;
        errors.Add($"'{label}' is geen geldige datum.");
        return null;
    }

    /// <summary>The API answer to an error code from ServiceCatalog.SaveAsync.</summary>
    public static IResult SaveError(string? error) => error switch
    {
        "NotFound" => Results.NotFound(new { error }),
        "DuplicateName" => Results.BadRequest(new { errors = new[] { ServiceTexts.DuplicateName } }),
        "DuplicateNameInactive" => Results.BadRequest(new { errors = new[] { ServiceTexts.DuplicateNameInactive } }),
        "CopySourceNotFound" => Results.BadRequest(new { errors = new[] { ServiceTexts.CopySourceNotFound } }),
        _ => Results.BadRequest(new { error })
    };

    public static object ToDto(Service s, int futureReservations, List<ServiceAccessRule> rules, List<ServiceAssetType> types) => new
    {
        id = s.Id,
        name = s.Name,
        subtitle = s.Subtitle,
        icon = s.Icon,
        description = s.Description,
        instructions = RichText.Clean(s.Instructions),
        appointmentText = RichText.Clean(s.AppointmentText),
        slotMinutes = s.SlotMinutes,
        visibleFrom = s.VisibleFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        visibleUntil = s.VisibleUntil?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        changeDeadlineHours = s.ChangeDeadlineHours,
        reminderDays = s.ReminderDays,
        active = s.Active,
        assetTypes = AssetTypesToDto(types),
        showWhenCombined = s.ShowWhenCombined,
        futureReservations = futureReservations,
        showWithoutAccess = s.ShowWithoutAccess,
        access = AccessToDto(rules),
        accessSummary = AccessSummary.Describe(rules)
    };
}
