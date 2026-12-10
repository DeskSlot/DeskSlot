using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Ganss.Xss;

namespace DeskSlot.Core;

/// <summary>Server-side cleaning of editor HTML with a fixed allow-list (FO 9.3); everything else is removed.</summary>
public static class RichText
{
    private static readonly string[] Tags = { "p", "br", "strong", "em", "u", "ul", "ol", "li", "h2", "a", "aside" };

    // Removed including their content; other unknown elements keep their text.
    private const string DropWithContent = "script,style,template,noscript,iframe,object,embed,svg,math,textarea,select,title";

    public static string Clean(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return "";

        var body = new HtmlParser().ParseDocument("<!doctype html><html><body>" + html).Body!;
        foreach (var el in body.QuerySelectorAll(DropWithContent).ToList()) el.Remove();
        return CreateSanitizer().Sanitize(body.InnerHtml).Trim();
    }

    /// <summary>
    /// The same cleaning, for a mail: links without target and rel, because a mail program opens links
    /// itself and some mark target as suspect.
    /// </summary>
    public static string CleanForMail(string? html)
    {
        var clean = Clean(html);
        if (clean.Length == 0) return "";
        var body = new HtmlParser().ParseDocument("<!doctype html><html><body>" + clean).Body!;
        foreach (var a in body.QuerySelectorAll("a"))
        {
            a.RemoveAttribute("target");
            a.RemoveAttribute("rel");
        }
        return body.InnerHtml.Trim();
    }

    /// <summary>The number of visible characters (the text without the markup), for the limits of an edited text.</summary>
    public static int VisibleLength(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return 0;
        var body = new HtmlParser().ParseDocument("<!doctype html><html><body>" + html).Body!;
        return body.TextContent.Trim().Length;
    }

    /// <summary>
    /// Plain text as HTML that shows the same text: &amp;, &lt; and &gt; encoded, line breaks as &lt;br&gt;, in one
    /// paragraph. The migration InstructionsAsHtml does the same in SQL for the instructions that older versions saved as plain text.
    /// </summary>
    public static string FromPlainText(string? text)
    {
        var s = (text ?? "").Replace("\r", "");
        if (s.Length == 0) return "";
        return "<p>" + s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\n", "<br>") + "</p>";
    }

    private static HtmlSanitizer CreateSanitizer()
    {
        var s = new HtmlSanitizer();
        s.AllowedTags.Clear();
        foreach (var t in Tags) s.AllowedTags.Add(t);
        s.AllowedAttributes.Clear();
        s.AllowedAttributes.Add("href");
        s.AllowedClasses.Clear();
        s.AllowedCssProperties.Clear();
        s.AllowedAtRules.Clear();
        s.AllowedSchemes.Clear();
        s.AllowedSchemes.Add("https");
        s.AllowedSchemes.Add("mailto");
        s.UriAttributes.Clear();
        s.UriAttributes.Add("href");
        s.KeepChildNodes = true;

        s.PostProcessDom += (_, e) =>
        {
            foreach (var a in e.Document.QuerySelectorAll("a").ToList())
            {
                var href = a.GetAttribute("href") ?? "";
                if (href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                {
                    a.SetAttribute("target", "_blank");
                    a.SetAttribute("rel", "noopener noreferrer");
                }
                else Unwrap(a);   // relative or other schemes: keep only the text
            }
        };
        return s;
    }

    private static void Unwrap(IElement el)
    {
        var parent = el.Parent;
        if (parent is null) return;
        foreach (var child in el.ChildNodes.ToList()) parent.InsertBefore(child, el);
        el.Remove();
    }
}
