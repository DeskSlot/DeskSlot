using AngleSharp.Html.Parser;

namespace DeskSlot.Tests;

/// <summary>The visible text of an appointment text (HTML): its paragraphs and list items, separated by an empty line.</summary>
internal static class MailText
{
    public static string Of(string html) =>
        string.Join("\n\n", new HtmlParser().ParseDocument(html).QuerySelectorAll("p,li").Select(p => p.TextContent));
}
