using System.Globalization;

namespace DeskSlot.Core;

/// <summary>
/// The direct link to the calendar of one service (the invitation campaign):
/// <c>/?service=12</c>. No token and no campaign id, so nothing is followed; the page opens the calendar only when the
/// service is one of the tiles of the signed-in user, otherwise the tiles. The one place that reads and writes the
/// parameter on the server (the sign-in route keeps it, the mails of the campaign build it).
/// </summary>
public static class BookingLink
{
    /// <summary>The query parameter; app.js reads the same name.</summary>
    public const string ServiceParameter = "service";

    /// <summary>The local path of the link, for a return address or behind the web address of the app.</summary>
    public static string PathFor(int serviceId) => $"/?{ServiceParameter}={serviceId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>A service id from the parameter: only digits, greater than 0, within int; anything else is no id.</summary>
    public static int? ServiceOf(string? value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : null;

    /// <summary>Where to go back to after signing in: the link of the service when the parameter is valid, otherwise "/".</summary>
    public static string ReturnPath(string? serviceValue) => ServiceOf(serviceValue) is { } id ? PathFor(id) : "/";
}
