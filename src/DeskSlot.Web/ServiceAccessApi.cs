using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

/// <summary>
/// Access rules per service: the choice lists for the rule editor, the summary in plain sentences,
/// "test this user" and the separator of departments. Only for admins (the /api/admin group). Saving the rules goes
/// with the service itself (ServicesApi).
/// </summary>
public static class ServiceAccessApi
{
    /// <summary>
    /// The rules in the editor (not yet saved), and optionally a user to test: a known user (UserId), or typed values.
    /// </summary>
    public sealed record CheckRequest(AccessDto? Access, string? UserId, string? Organization, string? Department, bool Typed = false, int? ServiceId = null);
    public sealed record SeparatorRequest(string? Separator);
    /// <summary>A personal exception. On a change the person stays the same (UserId and Email are ignored).</summary>
    public sealed record PersonalRequest(string? UserId, string? Email, string? Kind, string? Remark, string? EndDate, bool ConfirmImpact = false);
    public sealed record ConfirmRequest(bool ConfirmImpact = false);
    /// <summary>The text typed to find a person: in the body, never in the address.</summary>
    public sealed record PeopleRequest(string? Q);

    /// <summary>
    /// The answer when future appointments would lose access: 409 with the numbers and the first appointments,
    /// so the screen can ask "Toch opslaan" or "Niet opslaan". Nothing has been saved.
    /// </summary>
    public static IResult ImpactConflict(AccessImpact impact) => Results.Json(new
    {
        error = "ConfirmAccessImpact",
        impact = new
        {
            count = impact.Count,
            notAssessed = impact.NotAssessed,
            more = impact.Count - impact.Listed.Count,
            items = impact.Listed.Select(i => new { date = i.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), time = i.Time, name = i.Name })
        }
    }, statusCode: StatusCodes.Status409Conflict);

    private static object PersonalDto(PersonalRow r, BookingService b) => new
    {
        id = r.Item.Id,
        userId = r.Item.UserId,
        name = r.Name,
        email = r.Email,
        organization = r.Organization,
        linked = r.Linked,
        kind = PersonalAccessRules.Key(r.Item.Kind),
        remark = r.Item.Remark,
        endDate = r.Item.EndDate?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        expired = r.Expired,
        createdBy = AuditWho.Display(r.Item.CreatedBy),
        created = b.Local(r.Item.CreatedUtc).ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
    };

    private static async Task<IResult> PersonalAnswer(PersonalResult r, int serviceId, PersonalAccessStore store, BookingService b) =>
        r.Error is { } error ? Results.BadRequest(new { errors = new[] { error } })
        : r.Impact is { } impact ? ImpactConflict(impact)
        : Results.Ok(new { items = (await store.ListAsync(serviceId)).Select(x => PersonalDto(x, b)) });

    public static void Map(RouteGroupBuilder admin)
    {
        // Personal exceptions per service: each change is saved at once, with an audit line.
        admin.MapGet("/services/{id:int}/personal", async (int id, PersonalAccessStore store, BookingService b) => Results.Ok(new
        {
            items = (await store.ListAsync(id)).Select(x => PersonalDto(x, b)),
            limits = new { max = PersonalAccessLimits.MaxPerService, remark = PersonalAccessLimits.MaxRemark, search = PersonalAccessLimits.MinSearch }
        }));
        // POST only because the search text is in the body; it changes nothing and writes no audit line.
        admin.MapPost("/access/people/search", async (PeopleRequest? req, PersonalAccessStore store) => Results.Ok(new { people = await store.SuggestAsync(req?.Q) }));
        admin.MapPost("/services/{id:int}/personal", async (int id, PersonalRequest req, ClaimsPrincipal user, PersonalAccessStore store, BookingService b) =>
            await PersonalAnswer(await store.AddAsync(id, Input(req), AuditWho.Of(user), req.ConfirmImpact), id, store, b));
        admin.MapPut("/services/{id:int}/personal/{pid:int}", async (int id, int pid, PersonalRequest req, ClaimsPrincipal user, PersonalAccessStore store, BookingService b) =>
            await PersonalAnswer(await store.UpdateAsync(id, pid, Input(req), AuditWho.Of(user), req.ConfirmImpact), id, store, b));
        admin.MapPost("/services/{id:int}/personal/{pid:int}/delete", async (int id, int pid, ConfirmRequest req, ClaimsPrincipal user, PersonalAccessStore store, BookingService b) =>
            await PersonalAnswer(await store.DeleteAsync(id, pid, AuditWho.Of(user), req.ConfirmImpact), id, store, b));

        admin.MapGet("/access/values", async (AccessSettings access) => Results.Ok(new
        {
            organizations = await access.GetKnownAsync(),
            departments = (await access.GetKnownDepartmentsAsync()).Select(g => new { main = g.Main, departments = g.Departments }),
            separator = await access.GetSeparatorAsync(),
            attributes = AccessAttributes.All.Select(a => new { key = a, name = ServiceAccessTexts.AttributeName(a) }),
            operators = Enum.GetValues<AccessOperator>().Select(o => new { key = AccessOperators.Key(o), name = ServiceAccessTexts.OperatorName(o), list = AccessOperators.TakesList(o) }),
            limits = new { rules = AccessRuleLimits.MaxRules, conditions = AccessRuleLimits.MaxConditions, values = AccessRuleLimits.MaxValues, valueLength = AccessRuleLimits.MaxValueLength }
        }));

        // Checks the rules of the editor, gives the summary, and with a user the outcome: the same evaluation as booking.
        admin.MapPost("/access/check", async (CheckRequest req, AccessSettings access, IUserAttributeSource source, IDbContextFactory<AppDbContext> factory, BookingService booking) =>
        {
            var (rules, errors) = ServiceMapper.ParseAccess(req.Access ?? new AccessDto(null, null));
            var list = rules ?? new();
            object? test = null;
            if (errors.Count == 0 && (req.Typed || !string.IsNullOrEmpty(req.UserId)))
            {
                AccessSubject subject;
                object who;
                PersonalAccess? personal = null;
                if (req.Typed)
                {
                    if (!DevUserProvider.IsAttributeValue(req.Organization ?? "") || !DevUserProvider.IsAttributeValue(req.Department ?? ""))
                        return Results.BadRequest(new { errors = new[] { ServiceAccessTexts.TestBadValue(AccessRuleLimits.MaxValueLength) } });
                    subject = new AccessSubject("", req.Organization, req.Department);
                    who = new { name = "", organization = (req.Organization ?? "").Trim(), department = (req.Department ?? "").Trim() };
                }
                else
                {
                    await using var db = await factory.CreateDbContextAsync();
                    var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == req.UserId);
                    if (user is null) return Results.BadRequest(new { errors = new[] { ServiceAccessTexts.TestUserNotFound } });
                    subject = new AccessSubject(user.Id, user.Organization, user.Department);
                    who = new { name = user.DisplayName, organization = user.Organization, department = user.Department };
                    // The saved personal exception of this user for this service counts first.
                    if (req.ServiceId is int sid)
                        personal = PersonalAccessRules.ActiveFor(await db.PersonalAccess.AsNoTracking().Where(p => p.ServiceId == sid && p.UserId == user.Id).ToListAsync(),
                            sid, user.Id, booking.Today);
                }
                var needed = personal is null ? AccessEvaluator.Needed(list) : Array.Empty<string>();
                var values = await source.GetAsync(subject, needed);
                var decision = AccessEvaluator.Evaluate(list, personal, values, await access.GetSeparatorAsync());
                test = new
                {
                    allowed = decision.Allowed,
                    text = ServiceAccessTexts.TestResult(decision),
                    rule = decision.RuleNumber is int n ? ServiceAccessTexts.RuleName(decision.RuleKind!.Value, n) : null,
                    personal = decision.Personal is { } pa ? PersonalAccessRules.Key(pa.Kind) : null,
                    missing = decision.MissingAttributes.Select(ServiceAccessTexts.AttributeName),
                    user = who
                };
            }
            return Results.Ok(new { errors, summary = errors.Count == 0 ? AccessSummary.Describe(list) : "", test });
        });

        admin.MapPut("/access/separator", async (SeparatorRequest req, ClaimsPrincipal user, AccessSettings access) =>
            await access.SaveSeparatorAsync(req.Separator, AuditWho.Of(user)) is { } error
                ? Results.BadRequest(new { errors = new[] { error } })
                : Results.Ok(new { separator = await access.GetSeparatorAsync() }));
    }

    private static PersonalInput Input(PersonalRequest r) => new(r.UserId, r.Email, r.Kind, r.Remark, r.EndDate);
}
