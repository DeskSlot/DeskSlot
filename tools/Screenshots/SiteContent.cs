namespace DeskSlot.Screenshots;

/// <summary>
/// A picture on the site: the file in site/media, the picture of the tool it is cut from (artifacts/screenshots), the
/// part that is cut out (x, y, width, height in pixels of the source) and the alt text. The site is English; the
/// screens are Dutch until the English user page exists.
/// </summary>
public sealed record SiteImage(string File, string Source, int X, int Y, int Width, int Height, string Alt);

/// <summary>One slide: a picture and the text under it.</summary>
public sealed record Slide(SiteImage Image, string Text);

/// <summary>A slide show on the site; <see cref="Kind"/> is "phone" or "wide" (the frame around the pictures).</summary>
public sealed record Slideshow(string Id, string Kind, string Label, IReadOnlyList<Slide> Slides);

/// <summary>A video on the site with its steps: the captions (WebVTT) and the transcript under the video.</summary>
public sealed record SiteVideo(string Id, string Title, string Text, IReadOnlyList<string> Steps)
{
    public string File => $"video-{Id}.webm";
    public string Poster => $"video-{Id}-poster.png";
    public string Captions => $"video-{Id}.vtt";
}

/// <summary>
/// The one list of everything the program writes into site/index.html (between the markers &lt;!-- generated:… --&gt;)
/// and into site/media: the slide shows with their alt texts and the videos with their steps. The HTML
/// and this list cannot drift: every run of the tool writes the blocks again, and SiteTests compares them.
/// </summary>
public static class SiteContent
{
    private const int Phone = 390, PhoneHeight = 844;

    public static readonly Slideshow Booking = new("booking", "phone", "Book in four steps", new[]
    {
        new Slide(new SiteImage("booking-1-service.png", "user-tiles-390-light.png", 0, 340, Phone, PhoneHeight,
            "The booking page on a phone: tiles for replacing this person's laptop and phone, the only replacements that fit the devices registered to them in TOPdesk"),
            "With TOPdesk connected, only the services that fit your devices are shown."),
        new Slide(new SiteImage("booking-2-day.png", "user-calendar-390-light.png", 0, 0, Phone, PhoneHeight,
            "A month calendar for replacing a laptop, with the asset number of the laptop above it: working days with a free slot are green, the other days are grey"),
            "Green days have a free slot."),
        new Slide(new SiteImage("booking-3-time.png", "user-times-390-light.png", 0, 0, Phone, PhoneHeight,
            "The free times of the chosen day, as buttons grouped under Morning and Afternoon"),
            "Choose a time; it is held for you for a few minutes."),
        new Slide(new SiteImage("booking-4-confirm.png", "user-confirmation-390-light.png", 0, 0, Phone, PhoneHeight,
            "The confirmation: the service, the day and the time of the appointment, the instructions, and the laptop to bring with its asset number"),
            "Confirm. You see what to bring, and an invitation lands in your calendar.")
    });

    public static readonly Slideshow Desk = new("desk", "wide", "A day at the IT service desk", new[]
    {
        new Slide(new SiteImage("desk-1-today.png", "desk-day-1366-light.png", 240, 660, 1126, 634,
            "The list of today's appointments with the number per service, and per row the time, name, organisation, service and status"),
            "Today's appointments, per service."),
        new Slide(new SiteImage("desk-2-attended.png", "desk-day-1366-light.png", 240, 1150, 1126, 634,
            "Rows of the day list with the buttons Attended and Not attended next to each appointment that has started"),
            "Mark who attended with one click."),
        new Slide(new SiteImage("desk-3-invite.png", "desk-noshow-1366-light.png", 0, 0, 1366, 768,
            "A dialog after marking someone as not attended, asking whether to send a new invitation to book again"),
            "Missed it? Send a fresh invitation."),
        new Slide(new SiteImage("desk-4-dayreport.png", "admin-dayreport-1366-light.png", 0, 0, 1366, 768,
            "The settings of the day report: the list of the next working day is e-mailed to the desk at a set time"),
            "Print the day list or have it e-mailed every afternoon."),
        new Slide(new SiteImage("desk-5-cancel.png", "desk-cancel-1366-light.png", 0, 0, 1366, 768,
            "A dialog to cancel an appointment, with a required reason that is sent to the user"),
            "Close a day and cancel with a reason; users are told.")
    });

    public static readonly Slideshow Campaign = new("campaign", "wide", "Invite everyone whose device is due", new[]
    {
        new Slide(new SiteImage("campaign-1-preview.png", "admin-campaign-preview-1366-light.png", 240, 310, 1126, 634,
            "The preview of a campaign: how many people were read from TOPdesk, how many get an invitation per service, and why the others do not"),
            "Preview who gets an invitation, with the same rules as the tiles."),
        new Slide(new SiteImage("campaign-2-sending.png", "admin-campaign-sending-1366-light.png", 240, 320, 1126, 634,
            "The sending of a running campaign: the number of people per state, the mails sent, the next send day and the reasons people dropped out"),
            "Invitations and reminders go out spread over the send days."),
        new Slide(new SiteImage("campaign-3-participants.png", "admin-campaign-participants-1366-light.png", 240, 230, 1126, 634,
            "The participants of a campaign with their service, asset, state and the dates of their mails"),
            "Follow every participant: invited, booked or dropped out, with the reason."),
        new Slide(new SiteImage("campaign-4-noresponse.png", "admin-campaign-noresponse-1366-light.png", 240, 230, 1126, 634,
            "The participants filtered on no response, with buttons to export the list to Excel or CSV"),
            "Export who did not respond, to follow up yourself."),
        new Slide(new SiteImage("campaign-5-alerts.png", "admin-alerts-1366-light.png", 0, 0, 1366, 768,
            "The settings of alerts by e-mail: the recipients get a mail when the link with TOPdesk fails, while it lasts and when it works again"),
            "Get an e-mail when TOPdesk stops answering, and when it is back.")
    });

    public static readonly IReadOnlyList<Slideshow> Slideshows = new[] { Booking, Desk, Campaign };

    public static readonly SiteVideo BookingVideo = new("booking", "Booking an appointment on a phone",
        "A user books a time at the IT service desk, from the choice of service to the confirmation.", new[]
        {
            "The booking page on a phone shows only the services that fit this user's devices.",
            "Pick the service you need.",
            "Green days have a free slot. Pick a day.",
            "Only free times are listed. Choose one.",
            "The time is held for you for a few minutes; the countdown shows how long.",
            "Confirm. You see what to bring, and an invitation lands in your calendar."
        });

    public static readonly SiteVideo DeskVideo = new("desk", "A day at the IT service desk",
        "Desk staff work through today's list: who came, who did not, and a cancellation.", new[]
        {
            "The day list shows today's appointments, per service.",
            "Someone arrived: mark them as attended.",
            "Someone did not come: mark them as not attended.",
            "The desk can send a fresh invitation to book again.",
            "An appointment can be cancelled with a reason; the user gets an e-mail.",
            "Cancelled appointments stay listed below the day, with the reason."
        });

    public static readonly SiteVideo ServiceVideo = new("service", "Setting up a service",
        "An administrator adds a service with a combined icon and a rule for who may book it.", new[]
        {
            "Administrators add services in the admin portal.",
            "Give the service a name and a subtitle.",
            "Choose an icon, or combine two.",
            "Decide who may book it: here only one organisation.",
            "Save. Users of that organisation can book it at once."
        });

    public static readonly IReadOnlyList<SiteVideo> Videos = new[] { BookingVideo, DeskVideo, ServiceVideo };

    /// <summary>The picture for links in chat apps and social media (og:image), 1200 × 630.</summary>
    public const string OgImage = "og-image.png";
    public const string OgImageAlt = "DeskSlot: appointment booking for IT service desks";

    /// <summary>The limits of the site: the tool stops with an error above them.</summary>
    public const long MaxVideoBytes = 5L * 1024 * 1024, MaxSiteBytes = 50L * 1024 * 1024;
    public static readonly TimeSpan MaxVideoLength = TimeSpan.FromSeconds(45), MinVideoLength = TimeSpan.FromSeconds(30);
}
