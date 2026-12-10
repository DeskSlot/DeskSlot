using System.Globalization;
using DeskSlot.Core;
using DeskSlot.Data;

namespace DeskSlot.Web;

public static class StartPageMapper
{
    public static StartPageText Parse(StartPageDto d) => new(d.Title ?? "", d.Subtitle ?? "", d.Body ?? "");

    public static object ToDto(StartPageText t) => new { title = t.Title, subtitle = t.Subtitle, body = t.Body };

    public static object ToDto(StartPageVersion v, TimeZoneInfo zone) => new
    {
        number = v.Number,
        title = v.Title,
        subtitle = v.Subtitle,
        body = v.Body,
        time = LocalTime.Format(v.WhenUtc, zone),
        who = AuditWho.Display(v.Who),
        action = v.Note
    };
}
