using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using AngleSharp;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace DeskSlot.Core;

// The text of the appointment as HTML from a template. One building block
// for the invitation, the reminder and the daily report by mail.

/// <summary>
/// The colours of the mail frame, read from tokens.css (colours only there; a mail cannot use CSS
/// variables). The light values of the first :root block. A missing token leaves that colour out of the frame.
/// </summary>
public sealed record MailColors(string? Page = null, string? Card = null, string? Text = null, string? Muted = null,
    string? Accent = null, string? OnAccent = null, string? Border = null, string? Tint = null, string? Font = null)
{
    public static MailColors FromTokens(string css)
    {
        var root = Regex.Match(css ?? "", @":root\s*\{(?<b>[^}]*)\}");
        var block = root.Success ? root.Groups["b"].Value : "";
        string? Color(string name)
        {
            var m = Regex.Match(block, $@"--{name}\s*:\s*(?<v>#(?:[0-9a-fA-F]{{6}}|[0-9a-fA-F]{{3}}))\s*;");
            return m.Success ? m.Groups["v"].Value.ToLowerInvariant() : null;
        }
        var font = Regex.Match(block, @"--font\s*:\s*(?<v>[^;]+);");
        // In a style attribute between double quotes: font names get single quotes.
        var fontValue = font.Success ? font.Groups["v"].Value.Trim().Replace('"', '\'') : null;
        return new MailColors(Color("bg"), Color("card"), Color("tx"), Color("mut"), Color("pri"), Color("onbtn"), Color("bd"), Color("tint"), fontValue);
    }
}

/// <summary>What the frame needs besides the text: the organisation name (tab Instellingen) and the colours.</summary>
public sealed record MailFrame(string OrganizationName, MailColors Colors)
{
    public static readonly MailFrame Default = new(PortalOptions.DefaultOrganizationName, new MailColors());
}

public interface IMailFrameProvider
{
    Task<MailFrame> GetAsync();
}

public sealed class StaticMailFrame : IMailFrameProvider
{
    public StaticMailFrame(MailFrame frame) => Current = frame;
    public MailFrame Current { get; set; }
    public Task<MailFrame> GetAsync() => Task.FromResult(Current);
}

/// <summary>
/// The values that are filled in. Name, service, date and time are plain text; they are always encoded. LinkText: the
/// text of {link}; null = <see cref="AppointmentTexts.LinkText"/> (the standard text of the invitation has its own).
/// GivenName: the first name of the user (Users.GivenName), null or empty when unknown; {aanhef} then
/// falls back on Name (<see cref="Salutation.For"/>). Salutation false: {aanhef} stays as typed (the day report).
/// Assets: the assets of the appointment for {middelen}, only in the
/// appointment and the reminder; empty: the paragraph with {middelen} is left out; null: {middelen} stays as typed.
/// </summary>
public sealed record AppointmentValues(string Name, string Service, string Date, string Time, string Instructions, string AppUrl, string? LinkText = null,
    string? Day = null, string? Count = null, string? Reason = null, string? GivenName = null, bool Salutation = true,
    IReadOnlyList<BookedAsset>? Assets = null, string? Deadline = null, bool AssetsPlain = false);

/// <summary>
/// The whole salutation of {aanhef}, in one place: the first name; otherwise the part after the first
/// comma of the display name ("Vries, Jan de" becomes "Jan de", the prefix stays on purpose); otherwise the whole
/// display name; otherwise a salutation without a name. Plain text: the caller inserts it as a text node (encoded).
/// </summary>
public static class Salutation
{
    public static string For(string? givenName, string? displayName)
    {
        var given = Clean(givenName);
        if (given.Length > 0) return Named(given);
        var name = Clean(displayName);
        var comma = name.IndexOf(',');
        if (comma >= 0)
        {
            var after = Clean(name[(comma + 1)..]);
            // "Vries," (nothing after the comma): the name before it, as for a name without a comma.
            name = after.Length > 0 ? after : Clean(name[..comma]);
        }
        return name.Length > 0 ? Named(name) : AppointmentTexts.SalutationWithoutName;
    }

    private static string Named(string name) => string.Format(CalendarTexts.Culture, AppointmentTexts.SalutationWithName, name);

    /// <summary>Trimmed, every run of white space (also a line break or tab) one space, other control characters away.</summary>
    private static string Clean(string? s) =>
        string.Join(' ', new string((s ?? "").Where(c => !char.IsControl(c) || char.IsWhiteSpace(c)).ToArray())
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

/// <summary>
/// Builds the HTML of the appointment: a fixed frame (tables with inline styles, at most 600 pixels, no images, no
/// external sources, explicit background and text colours so it stays readable in dark mode) around the template.
/// Order: the template is cleaned first (the allow-list of the start page, without target), and only then are the
/// placeholders replaced, in one pass over the text of the cleaned template. A value is inserted as a new node and is
/// never looked at again, so a name with "{link}" stays text; placeholders inside an attribute are never replaced.
/// An unknown placeholder stays as typed (the admin sees it in the preview).
/// </summary>
public static partial class AppointmentHtml
{
    public const int MaxWidth = 600;
    public static readonly string[] Placeholders = { "aanhef", "naam", "dienst", "datum", "tijd", "instructies", "middelen", "link" };

    // {dag} and {aantal} only in the day report, {reden} only in the cancellation by the desk,
    // {middelen} only in the appointment and the reminder: elsewhere they stay as typed, like an unknown
    // placeholder. {aanhef} everywhere except the day report. {uiterlijk} only in the mails of a campaign
    // where {middelen} is the plain list without "Neem mee:" (AssetsPlain).
    [GeneratedRegex(@"\{(aanhef|naam|dienst|datum|tijd|instructies|middelen|link|dag|aantal|reden|uiterlijk)\}")]
    private static partial Regex PlaceholderPattern();

    private static readonly string[] Blocks = { "P", "LI", "H2", "ASIDE" };

    /// <summary>The text of the service; when empty the default text of the tab; when that is empty the text in the code.</summary>
    public static string ChooseTemplate(string? serviceText, string? defaultText)
    {
        var own = RichText.CleanForMail(serviceText);
        if (RichText.VisibleLength(own) > 0) return own;
        var standard = RichText.CleanForMail(defaultText);
        return RichText.VisibleLength(standard) > 0 ? standard : RichText.CleanForMail(AppointmentTexts.DefaultTemplate);
    }

    /// <summary>The filled-in text without the frame (an HTML fragment).</summary>
    public static string Content(string template, AppointmentValues v, MailColors colors)
    {
        var doc = new HtmlParser().ParseDocument("<!doctype html><html><body>" + RichText.CleanForMail(template));
        var body = doc.Body!;
        var instructions = RichText.CleanForMail(v.Instructions);
        var appUrl = (v.AppUrl ?? "").Trim();

        // Without a web address the sentence with the link is left out completely (no broken link); without assets the
        // sentence with {middelen} likewise.
        if (appUrl.Length == 0) LeaveOut(body, "{link}");
        if (v.Assets is { Count: 0 }) LeaveOut(body, "{middelen}");

        foreach (var t in TextNodes(body).ToList())
        {
            if (t.Parent is null || !PlaceholderPattern().IsMatch(t.Data)) continue;
            // "{instructies}" alone in a paragraph: the instructions take the place of the whole paragraph.
            if (t.Data.Trim() == "{instructies}" && t.Parent is IElement { TagName: "P" } p && p.ChildNodes.Length == 1)
            {
                foreach (var n in AsBlocks(doc, Fragment(doc, instructions))) p.Parent!.InsertBefore(n, p);
                p.Remove();
                continue;
            }
            var parent = t.Parent;
            var last = 0;
            foreach (Match m in PlaceholderPattern().Matches(t.Data))
            {
                if (m.Index > last) parent.InsertBefore(doc.CreateTextNode(t.Data[last..m.Index]), t);
                foreach (var n in Value(doc, m.Groups[1].Value, v, instructions, appUrl)) parent.InsertBefore(n, t);
                last = m.Index + m.Length;
            }
            if (last < t.Data.Length) parent.InsertBefore(doc.CreateTextNode(t.Data[last..]), t);
            t.Parent!.RemoveChild(t);
        }

        Style(body, colors);
        return body.InnerHtml.Trim();
    }

    private static IEnumerable<INode> Value(IDocument doc, string key, AppointmentValues v, string instructions, string appUrl) => key switch
    {
        "aanhef" => new INode[] { doc.CreateTextNode(v.Salutation ? Salutation.For(v.GivenName, v.Name) : "{aanhef}") },
        "naam" => new INode[] { doc.CreateTextNode(v.Name ?? "") },
        "dienst" => new INode[] { doc.CreateTextNode(v.Service ?? "") },
        "datum" => new INode[] { doc.CreateTextNode(v.Date ?? "") },
        "tijd" => new INode[] { doc.CreateTextNode(v.Time ?? "") },
        "instructies" => Fragment(doc, instructions),
        "dag" => new INode[] { doc.CreateTextNode(v.Day ?? "{dag}") },
        "aantal" => new INode[] { doc.CreateTextNode(v.Count ?? "{aantal}") },
        "reden" => new INode[] { doc.CreateTextNode(v.Reason ?? "{reden}") },
        "middelen" => new INode[] { doc.CreateTextNode(v.Assets is null ? "{middelen}" : v.AssetsPlain ? BookedAssets.Enumeration(v.Assets) : BookedAssets.Sentence(v.Assets)) },
        "uiterlijk" => new INode[] { doc.CreateTextNode(v.Deadline ?? "{uiterlijk}") },
        _ => Link(doc, appUrl, v.LinkText ?? AppointmentTexts.LinkText)
    };

    /// <summary>Removes the block (paragraph, list item) with this placeholder, or only the placeholder outside a block.</summary>
    private static void LeaveOut(IElement body, string placeholder)
    {
        foreach (var t in TextNodes(body).Where(t => t.Data.Contains(placeholder)).ToList())
        {
            if (t.Parent is null) continue;
            var block = t.GetAncestors().OfType<IElement>().FirstOrDefault(e => Blocks.Contains(e.TagName));
            if (block is not null) block.Remove();
            else t.Data = t.Data.Replace(placeholder, "");
        }
    }

    private static IEnumerable<INode> Link(IDocument doc, string appUrl, string text)
    {
        if (appUrl.Length == 0) return Array.Empty<INode>();
        var a = doc.CreateElement("a");
        a.SetAttribute("href", appUrl);
        a.TextContent = text;
        return new INode[] { a };
    }

    private static List<INode> Fragment(IDocument doc, string html)
    {
        if (html.Length == 0) return new List<INode>();
        var holder = doc.CreateElement("div");
        holder.InnerHtml = html;
        return holder.ChildNodes.ToList();
    }

    /// <summary>Loose text and inline elements at the top of the instructions go into a paragraph of their own.</summary>
    private static List<INode> AsBlocks(IDocument doc, List<INode> nodes)
    {
        var result = new List<INode>();
        IElement? run = null;
        foreach (var n in nodes)
        {
            if (n is IElement e && (Blocks.Contains(e.TagName) || e.TagName is "UL" or "OL")) { result.Add(n); run = null; continue; }
            if (run is null)
            {
                if (n is IText { Data: var d } && string.IsNullOrWhiteSpace(d)) continue;
                run = doc.CreateElement("p");
                result.Add(run);
            }
            run.AppendChild(n);
        }
        return result;
    }

    private static IEnumerable<IText> TextNodes(INode root) => root.GetDescendants().OfType<IText>();

    /// <summary>Inline styles per element: mail programs ignore style sheets, and Outlook uses the Word engine.</summary>
    private static void Style(IElement body, MailColors c)
    {
        string Css(params string?[] parts) => string.Join(";", parts.Where(p => p is not null));
        string? Col(string prop, string? value) => value is null ? null : prop + ":" + value;
        foreach (var e in body.QuerySelectorAll("p")) e.SetAttribute("style", Css("margin:0 0 12px 0"));
        foreach (var e in body.QuerySelectorAll("h2")) e.SetAttribute("style", Css("margin:16px 0 8px 0", "font-size:18px", Col("color", c.Accent)));
        foreach (var e in body.QuerySelectorAll("ul,ol")) e.SetAttribute("style", Css("margin:0 0 12px 0", "padding-left:24px"));
        foreach (var e in body.QuerySelectorAll("a")) e.SetAttribute("style", Css(Col("color", c.Accent), "text-decoration:underline"));
        foreach (var e in body.QuerySelectorAll("aside"))
            e.SetAttribute("style", Css("display:block", "margin:0 0 12px 0", "padding:8px 12px", Col("background-color", c.Tint),
                c.Accent is null ? null : "border-left:4px solid " + c.Accent, Col("color", c.Text)));
    }

    /// <summary>The whole message: the frame with the organisation name, the text and a closing line.</summary>
    /// <param name="footer">The closing line; null = the one of the appointment (a reminder has its own).</param>
    public static string Document(MailFrame frame, string content, string? footer = null)
    {
        var c = frame.Colors;
        string Attr(string name, string? value) => value is null ? "" : $" {name}=\"{value}\"";
        string Css(params string?[] parts) => string.Join(";", parts.Where(p => p is not null));
        string? Col(string prop, string? value) => value is null ? null : prop + ":" + value;
        var font = Col("font-family", c.Font);
        var org = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(frame.OrganizationName) ? PortalOptions.DefaultOrganizationName : frame.OrganizationName.Trim());
        var w = MaxWidth.ToString(CultureInfo.InvariantCulture);
        var border = c.Border is null ? null : "border:1px solid " + c.Border;
        var line = c.Border is null ? null : "border-top:1px solid " + c.Border;
        return "<!DOCTYPE html>\n" +
            $"<html lang=\"{AppointmentTexts.Language}\"><head><meta charset=\"utf-8\"><meta name=\"color-scheme\" content=\"light\"><meta name=\"supported-color-schemes\" content=\"light\"></head>\n" +
            $"<body style=\"{Css("margin:0", "padding:0", Col("background-color", c.Page), Col("color", c.Text), font)}\">\n" +
            $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"{Attr("bgcolor", c.Page)} style=\"{Css(Col("background-color", c.Page))}\"><tr><td align=\"center\" style=\"padding:16px 8px\">\n" +
            $"<!--[if mso]><table role=\"presentation\" width=\"{w}\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"><tr><td><![endif]-->\n" +
            $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" border=\"0\"{Attr("bgcolor", c.Card)} style=\"{Css("width:100%", "max-width:" + w + "px", Col("background-color", c.Card), border)}\">\n" +
            $"<tr><td{Attr("bgcolor", c.Accent)} style=\"{Css("padding:16px 24px", Col("background-color", c.Accent), Col("color", c.OnAccent), font, "font-size:18px", "font-weight:bold")}\">{org}</td></tr>\n" +
            $"<tr><td{Attr("bgcolor", c.Card)} style=\"{Css("padding:24px", Col("background-color", c.Card), Col("color", c.Text), font, "font-size:15px", "line-height:1.5")}\">{content}</td></tr>\n" +
            $"<tr><td{Attr("bgcolor", c.Card)} style=\"{Css("padding:12px 24px", line, Col("background-color", c.Card), Col("color", c.Muted), font, "font-size:12px")}\">{WebUtility.HtmlEncode(footer ?? AppointmentTexts.Footer)}</td></tr>\n" +
            "</table>\n<!--[if mso]></td></tr></table><![endif]-->\n</td></tr></table>\n</body></html>";
    }

    public static string Build(MailFrame frame, string template, AppointmentValues values, string? footer = null) =>
        Document(frame, Content(template, values, frame.Colors), footer);
}

/// <summary>The moment of the preview: a working day a week from now at 10:00 in the time zone of the app (test data).</summary>
public static class AppointmentPreview
{
    /// <summary>The page of an expired or unknown preview: one sentence, nothing to load, so it fits the
    /// preview policy. In the font and colours of the text of the mail frame: an inline
    /// style with the values of tokens.css (MailColors), which the preview policy allows; a missing token is left out.</summary>
    public static string ExpiredPage(MailColors c)
    {
        string? Col(string prop, string? value) => value is null ? null : prop + ":" + value;
        var style = string.Join(";", new[] { "margin:0", "padding:24px", Col("background-color", c.Card), Col("color", c.Text), Col("font-family", c.Font),
            "font-size:15px", "line-height:1.5" }.Where(p => p is not null));
        return "<!DOCTYPE html><html lang=\"" + AppointmentTexts.Language + "\"><head><meta charset=\"utf-8\"><meta name=\"color-scheme\" content=\"light\"><title>" +
            System.Net.WebUtility.HtmlEncode(AppointmentTexts.PreviewExpiredTitle) + "</title></head><body style=\"" + style + "\"><p style=\"margin:0\">" +
            System.Net.WebUtility.HtmlEncode(AppointmentTexts.PreviewExpired) + "</p></body></html>";
    }

    /// <summary>
    /// The preview with inert links: every link loses its address (href, target), so a click in
    /// the sandboxed iframe goes nowhere; the inline style keeps it looking like a link. Only for the preview; the real
    /// appointment and e-mail keep their links. The sandbox itself stays as it is.
    /// </summary>
    public static string InertLinks(string html)
    {
        var doc = new HtmlParser().ParseDocument(html);
        foreach (var a in doc.QuerySelectorAll("a"))
        {
            a.RemoveAttribute("href");
            a.RemoveAttribute("target");
        }
        return doc.ToHtml();
    }

    public static DateTime Start(DateTime nowUtc, string timeZoneId)
    {
        var zone = TimeZoneHelper.Find(timeZoneId);
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), zone)).AddDays(7);
        while (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) day = day.AddDays(1);
        return TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(new TimeOnly(10, 0)), zone);
    }
}

/// <summary>
/// The one source of the web address of the app (the page Instellingen, tabblad Algemeen; PortalSettings).
/// Every mail and preview asks it here, never from a copy.
/// </summary>
public interface IAppUrlProvider
{
    /// <summary>"https://host/" or "" when not set.</summary>
    Task<string> GetAppUrlAsync();
}

public sealed class StaticAppUrl(string appUrl) : IAppUrlProvider
{
    public string Current { get; set; } = appUrl;
    public Task<string> GetAppUrlAsync() => Task.FromResult(Current);
}

/// <summary>Checks of the web address of the app (the page Instellingen, tabblad Algemeen): the address behind {link}.</summary>
public static class AppUrlRules
{
    /// <summary>
    /// A warning when the web address names another host than the one the admin uses now (only the host
    /// name, case insensitive; port and path do not count). Null when they match, when the address is empty or not
    /// valid (that has its own message), or when the request host is unknown.
    /// </summary>
    public static string? HostMismatch(string? appUrl, string? requestHost)
    {
        var host = (requestHost ?? "").Trim().TrimEnd('.');
        var s = (appUrl ?? "").Trim();
        if (host.Length == 0 || s.Length == 0 || Check(s) is not null || !Uri.TryCreate(s, UriKind.Absolute, out var u)) return null;
        return string.Equals(u.Host, host, StringComparison.OrdinalIgnoreCase)
            ? null
            : string.Format(CultureInfo.InvariantCulture, AppointmentTexts.AppUrlOtherHost, Normalize(s), host.ToLowerInvariant());
    }

    public const int MaxLength = 200;

    /// <summary>"https://host/" (with port if given), or "" for empty. Expects a checked address.</summary>
    public static string Normalize(string? url)
    {
        var s = (url ?? "").Trim();
        if (s.Length == 0 || !Uri.TryCreate(s, UriKind.Absolute, out var u)) return s;
        return u.GetLeftPart(UriPartial.Authority).ToLowerInvariant() + "/";
    }

    /// <summary>Null if acceptable (empty is acceptable: then the link is left out), otherwise the Dutch reason.</summary>
    public static string? Check(string? url)
    {
        var s = (url ?? "").Trim();
        if (s.Length == 0) return null;
        if (s.Length > MaxLength) return string.Format(CultureInfo.InvariantCulture, AppointmentTexts.UrlTooLong, MaxLength);
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return AppointmentTexts.UrlInvalid;
        if (u.Scheme != Uri.UriSchemeHttps) return AppointmentTexts.UrlNotHttps;
        if (u.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || System.Net.IPAddress.TryParse(u.Host.Trim('[', ']'), out _)) return AppointmentTexts.UrlIpAddress;
        if (u.HostNameType != UriHostNameType.Dns || !u.Host.Contains('.') || u.Host.EndsWith('.')) return AppointmentTexts.UrlNoDot;
        if (!string.IsNullOrEmpty(u.UserInfo)) return AppointmentTexts.UrlUserInfo;
        if (u.AbsolutePath != "/" || !string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment)) return AppointmentTexts.UrlPath;
        return null;
    }
}

/// <summary>Texts of the appointment text and its settings, in one place.</summary>
public static class AppointmentTexts
{
    public const string Language = "nl";
    /// <summary>
    /// The text in the code, used when the service and the tab have none. The first sentence is the former fixed
    /// opening (CalendarTexts.BodyIntro), so an existing installation keeps it after the update.
    /// </summary>
    public const string DefaultTemplate =
        "<p>{aanhef} je hebt een afspraak voor {dienst} op {datum} om {tijd}.</p>" +
        "<p>{instructies}</p>" +
        "<p>{middelen}</p>" +
        "<p>Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}</p>";
    public const string LinkText = "Je afspraken bekijken";
    /// <summary>{aanhef}: {0} = the first name, or the name from the display name.</summary>
    public const string SalutationWithName = "Beste {0},";
    /// <summary>{aanhef} without any name.</summary>
    public const string SalutationWithoutName = "Goedendag,";
    public const string Footer = "Deze afspraak is automatisch gemaakt door het reserveringssysteem.";

    /// <summary>Test data of the preview (never a real person).</summary>
    public const string PreviewName = "Jan Voorbeeld";
    /// <summary>The first name of the test data, so the preview and the test mail show {aanhef} with a first name.</summary>
    public const string PreviewGivenName = "Jan";
    public const string PreviewService = "Voorbeelddienst";
    public const string PreviewInstructions = "<p>Neem je oude apparaat en de lader mee.</p>";
    /// <summary>Shown above a preview when the web address is empty: the sentence with {link} is left out.</summary>
    public const string NoAppUrl = "Het webadres van de app is niet ingesteld: de zin met de link wordt weggelaten.";
    public const string PreviewNameTooLong = "De naam of ondertitel van de dienst is te lang voor het voorbeeld.";
    /// <summary>The frame of an expired or unknown preview. One address serves every preview, and an
    /// expired one is gone, so the sentence names the buttons together (they all begin with Voorbeeld).</summary>
    public const string PreviewExpiredTitle = "Voorbeeld verlopen";
    public const string PreviewExpired = "Dit voorbeeld is verlopen (een voorbeeld blijft 10 minuten bewaard); klik opnieuw op de knop Voorbeeld.";

    public const int MaxVisible = 2000;
    public const int MaxHtml = 20000;
    public const string TextTooLong = "De tekst van de afspraak mag maximaal {0} tekens hebben.";
    public const string TextHtmlTooLong = "De tekst van de afspraak heeft te veel opmaak (maximaal {0} tekens inclusief opmaak). Maak de tekst korter of gebruik minder opmaak.";

    /// <summary>Shown in the help text of the field (sent by the server, so wwwroot holds no web address).</summary>
    public const string AppUrlExample = "https://deskslot.example.nl/";
    /// <summary>{0} = the web address, {1} = the host name of the admin screen now.</summary>
    public const string AppUrlOtherHost = "Het webadres van de app ({0}) is niet de naam waarop je dit beheer gebruikt ({1}). De links in de e-mails en de aanmelding met SSO moeten dezelfde naam gebruiken.";
    public const string UrlTooLong = "Het webadres van de app mag maximaal {0} tekens hebben.";
    public const string UrlInvalid = "Het webadres van de app is geen geldig webadres.";
    public const string UrlNotHttps = "Het webadres van de app moet met https:// beginnen.";
    public const string UrlIpAddress = "Gebruik in het webadres van de app de naam van de server, geen IP-adres.";
    public const string UrlNoDot = "Gebruik in het webadres van de app de volledige naam, met punt (bijvoorbeeld deskslot.example.nl).";
    public const string UrlUserInfo = "Het webadres van de app mag geen gebruikersnaam of wachtwoord bevatten.";
    public const string UrlPath = "Het webadres van de app is alleen het begin van het adres, zonder pad, ? of # (bijvoorbeeld https://deskslot.example.nl/).";
}
