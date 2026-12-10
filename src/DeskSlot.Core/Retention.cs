using System.Globalization;

namespace DeskSlot.Core;

/// <summary>
/// Settings of the clean-up task for the retention period, stored as JSON under the
/// Settings key "retention". Off by default everywhere: an admin first looks at the preview and switches it on himself.
/// </summary>
public sealed class RetentionOptions
{
    public bool Enabled { get; set; }
    /// <summary>"HH:mm" in the time zone of the app; after the backup of 01:30.</summary>
    public string Time { get; set; } = RetentionRules.DefaultTime;
    /// <summary>Reservations, the calendar outbox, People and users: kept this many months.</summary>
    public int Months { get; set; } = RetentionRules.DefaultMonths;
    /// <summary>The audit log: kept this many months.</summary>
    public int AuditMonths { get; set; } = RetentionRules.DefaultMonths;
    /// <summary>The participants of a campaign (15): kept this many months after the campaign ended, never longer than <see cref="Months"/>.</summary>
    public int CampaignMonths { get; set; } = RetentionRules.DefaultCampaignMonths;

    public RetentionOptions Copy() => (RetentionOptions)MemberwiseClone();
    public TimeOnly GetTime() => TimeOnly.ParseExact(Time, "HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>The fixed values and limits of the clean-up task, in one place.</summary>
public static class RetentionRules
{
    /// <summary>02:30: after the daily backup of 01:30. The schedule handles summer and winter time
    /// like the backup (BackupSchedule): a time that does not exist moves to after the jump, a double one counts once.</summary>
    public const string DefaultTime = "02:30";
    public const int DefaultMonths = 12;
    public const int MinMonths = 3, MaxMonths = 60;
    public const int DefaultCampaignMonths = 3, MinCampaignMonths = 1, MaxCampaignMonths = 12;

    /// <summary>The period of the participants of a campaign: never longer than the general period (15).</summary>
    public static int CampaignPeriod(RetentionOptions o) => Math.Min(o.CampaignMonths, o.Months);
    /// <summary>Rows per transaction, so booking is never held up for long while the task runs.</summary>
    public const int BatchSize = 500;
    /// <summary>Wait after startup before a catch-up run: after the catch-up of the backup (2 minutes), not at the same time.</summary>
    public static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(3);

    public static List<string> Validate(RetentionOptions o)
    {
        var errors = new List<string>();
        if (!TimeOnly.TryParseExact(o.Time ?? "", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            errors.Add(RetentionTexts.InvalidTime);
        if (o.Months is < MinMonths or > MaxMonths)
            errors.Add(string.Format(CultureInfo.InvariantCulture, RetentionTexts.InvalidMonths, MinMonths, MaxMonths));
        if (o.AuditMonths is < MinMonths or > MaxMonths)
            errors.Add(string.Format(CultureInfo.InvariantCulture, RetentionTexts.InvalidAuditMonths, MinMonths, MaxMonths));
        if (o.CampaignMonths is < MinCampaignMonths or > MaxCampaignMonths)
            errors.Add(string.Format(CultureInfo.InvariantCulture, RetentionTexts.InvalidCampaignMonths, MinCampaignMonths, MaxCampaignMonths));
        return errors;
    }

    /// <summary>Older than this goes: "longer than the period ago" (strictly before), in UTC.</summary>
    public static DateTime Cutoff(DateTime nowUtc, int months) => nowUtc.AddMonths(-months);

    /// <summary>
    /// A catch-up run at startup: the task is on, and a planned moment lies after the last run (or, without a run,
    /// after the moment it was switched on or its time was changed) and is not later than now.
    /// </summary>
    public static bool CatchUpNeeded(DateTime? lastRunUtc, DateTime? anchorUtc, DateTime nowUtc, TimeOnly time, TimeZoneInfo zone)
    {
        var from = new[] { lastRunUtc, anchorUtc }.Max();
        return from is { } f && BackupSchedule.NextRunUtc(f, time, zone) <= nowUtc;
    }
}

/// <summary>What the task does (preview) or did (run), per kind; only numbers, never names or ids.</summary>
public sealed record RetentionCounts
{
    /// <summary>Reservations made anonymous (all personal fields empty; service, date, time and status stay).</summary>
    public int Reservations { get; init; }
    /// <summary>Of those, ended appointments that were still Booked and first became Unregistered.</summary>
    public int MarkedUnregistered { get; init; }
    public int Holds { get; init; }
    /// <summary>Rows of the calendar outbox that were done (sent, failed for good or not needed) and removed.</summary>
    public int CalendarRows { get; init; }
    /// <summary>Waiting rows of the calendar outbox for such reservations: they stay and are only counted.</summary>
    public int CalendarPending { get; init; }
    public int People { get; init; }
    public int Users { get; init; }
    public int AuditLines { get; init; }
    /// <summary>Participants of campaigns that ended longer than their period ago (with their mails).</summary>
    public int CampaignPeople { get; init; }

    public bool Nothing => Reservations + Holds + CalendarRows + People + Users + AuditLines + CampaignPeople == 0;
}
