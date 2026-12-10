using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskSlot.Core;

/// <summary>
/// Settings of the daily backup, stored as JSON under the Settings key "backup".
/// The initial value (until an admin saves) is on outside Development and off in Development.
/// </summary>
public sealed class BackupOptions
{
    public bool Enabled { get; set; } = true;
    /// <summary>"HH:mm" in the time zone of the app.</summary>
    public string Time { get; set; } = BackupRules.DefaultTime;
    public int DailyRetentionDays { get; set; } = BackupRules.DefaultDailyRetentionDays;
    /// <summary>Copies before a migration and before an update.</summary>
    public int CopyRetentionDays { get; set; } = BackupRules.DefaultCopyRetentionDays;

    public BackupOptions Copy() => (BackupOptions)MemberwiseClone();
    public TimeOnly GetTime() => TimeOnly.ParseExact(Time, "HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>The fixed values and limits of the backup, in one place.</summary>
public static class BackupRules
{
    /// <summary>01:30, not 02:00: in Europe and North America the clock changes between 02:00 and 03:00, so 02:00
    /// is skipped once a year and occurs twice once a year. The schedule handles that too (BackupSchedule).</summary>
    public const string DefaultTime = "01:30";
    public const int DefaultDailyRetentionDays = 14;
    public const int DefaultCopyRetentionDays = 30;
    public const int MinDailyRetentionDays = 1, MaxDailyRetentionDays = 90;
    public const int MinCopyRetentionDays = 1, MaxCopyRetentionDays = 365;
    /// <summary>At most this many backups in the list on the Settings tab.</summary>
    public const int ListCount = 10;
    /// <summary>Free space needed before a backup starts: twice the database (file plus WAL), and at least 50 MB.</summary>
    public const long MinFreeBytes = 50L * 1024 * 1024;
    public static long RequiredFreeBytes(long databaseBytes) => Math.Max(2 * databaseBytes, MinFreeBytes);

    public static List<string> Validate(BackupOptions o)
    {
        var errors = new List<string>();
        if (!TimeOnly.TryParseExact(o.Time ?? "", "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            errors.Add(BackupTexts.InvalidTime);
        if (o.DailyRetentionDays is < MinDailyRetentionDays or > MaxDailyRetentionDays)
            errors.Add(string.Format(CultureInfo.InvariantCulture, BackupTexts.InvalidDailyRetention, MinDailyRetentionDays, MaxDailyRetentionDays));
        if (o.CopyRetentionDays is < MinCopyRetentionDays or > MaxCopyRetentionDays)
            errors.Add(string.Format(CultureInfo.InvariantCulture, BackupTexts.InvalidCopyRetention, MinCopyRetentionDays, MaxCopyRetentionDays));
        return errors;
    }

    /// <summary>Warn on the tab: no successful backup at all, or the last one is older than 36 hours.</summary>
    public static readonly TimeSpan WarnAge = TimeSpan.FromHours(36);
    public static bool TooOld(DateTime? lastSuccessUtc, DateTime nowUtc) => lastSuccessUtc is not { } last || nowUtc - last > WarnAge;
}

public enum BackupKind { Daily, BeforeMigration, BeforeUpdate }

/// <summary>A file in the backup folder whose name matches one of the three fixed patterns exactly.
/// <paramref name="Stamp"/> is the date and time from the name (local time); <paramref name="Suffix"/> is "-wal" or
/// "-shm" for a side file of a copy before an update (the update script copies those along), otherwise empty.</summary>
public sealed record BackupFile(string Name, BackupKind Kind, DateTime Stamp, string Suffix)
{
    public bool IsMainFile => Suffix.Length == 0;
}

/// <summary>
/// The names of backup files and which ones may go. Pure functions without file access, so every rule
/// has its own unit test. Only names that match a pattern exactly count; everything else in the folder is never touched.
/// </summary>
public static class BackupFiles
{
    public const string TempExtension = ".tmp";
    private const string StampFormat = "yyyyMMdd-HHmmss";
    private static readonly Regex Pattern = new(@"^(?<prefix>.+)-(?<kind>daily|before-migration|before-update)-(?<stamp>\d{8}-\d{6})\.db(?<suffix>-wal|-shm)?$",
        RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    /// <summary>Name of a daily backup: prefix (the name of the database file without .db, normally "app") plus the local time.</summary>
    public static string DailyName(string prefix, DateTime local) => $"{prefix}-daily-{local.ToString(StampFormat, CultureInfo.InvariantCulture)}.db";

    /// <summary>The temporary name while a daily backup is written and checked; it matches no pattern.</summary>
    public static string TempName(string dailyName) => dailyName + TempExtension;

    /// <summary>Is this a temporary file of our own daily backup (left behind when the process stopped halfway)?</summary>
    public static bool IsOwnTemp(string name, string prefix) =>
        name.EndsWith(TempExtension, StringComparison.Ordinal) && Parse(name[..^TempExtension.Length], prefix) is { Kind: BackupKind.Daily, IsMainFile: true };

    /// <summary>The backup file for this name, or null if the name does not match a pattern exactly (case-sensitive,
    /// a real date, -wal and -shm only for a copy before an update).</summary>
    public static BackupFile? Parse(string name, string prefix)
    {
        var m = Pattern.Match(name);
        if (!m.Success || m.Groups["prefix"].Value != prefix) return null;
        if (!DateTime.TryParseExact(m.Groups["stamp"].Value, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)) return null;
        var kind = m.Groups["kind"].Value switch
        {
            "daily" => BackupKind.Daily,
            "before-migration" => BackupKind.BeforeMigration,
            _ => BackupKind.BeforeUpdate
        };
        var suffix = m.Groups["suffix"].Value;
        if (suffix.Length > 0 && kind != BackupKind.BeforeUpdate) return null;
        return new BackupFile(name, kind, stamp, suffix);
    }

    public static int RetentionDays(BackupKind kind, BackupOptions o) => kind == BackupKind.Daily ? o.DailyRetentionDays : o.CopyRetentionDays;

    /// <summary>
    /// The names to delete: files matching a pattern whose date in the name is more than the retention period before
    /// <paramref name="nowLocal"/>. The newest daily backup always stays, even when it is older (for example because
    /// making new ones has failed for days).
    /// </summary>
    public static IReadOnlyList<string> ToDelete(IEnumerable<string> names, string prefix, DateTime nowLocal, BackupOptions o)
    {
        var files = names.Select(n => Parse(n, prefix)).OfType<BackupFile>().ToList();
        var newestDaily = files.Where(f => f.Kind == BackupKind.Daily).OrderByDescending(f => f.Stamp).FirstOrDefault();
        return files
            .Where(f => f != newestDaily && f.Stamp < nowLocal.AddDays(-RetentionDays(f.Kind, o)))
            .Select(f => f.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The newest backups (main files only), newest first, for the list on the tab.</summary>
    public static IReadOnlyList<BackupFile> Newest(IEnumerable<string> names, string prefix, int count) =>
        names.Select(n => Parse(n, prefix)).OfType<BackupFile>().Where(f => f.IsMainFile)
            .OrderByDescending(f => f.Stamp).ThenBy(f => f.Name, StringComparer.Ordinal).Take(count).ToList();
}

/// <summary>When the daily backup runs, in the time zone of the app, with summer and winter time.</summary>
public static class BackupSchedule
{
    /// <summary>Catch up at startup when the last successful backup is older than this, or a planned moment was missed.</summary>
    public static readonly TimeSpan CatchUpAge = TimeSpan.FromHours(24);
    /// <summary>Wait after startup before a catch-up backup, so the app first starts quietly (the migration is already done).</summary>
    public static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The first planned moment strictly after <paramref name="afterUtc"/>. A time that does not exist on a day (the
    /// clock jumps forward) moves to the first minute after the jump; a time that occurs twice (the clock goes back)
    /// counts once, the first time.
    /// </summary>
    public static DateTime NextRunUtc(DateTime afterUtc, TimeOnly time, TimeZoneInfo zone)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc), zone));
        for (var d = day.AddDays(-1); ; d = d.AddDays(1))
        {
            var at = MomentUtc(d, time, zone);
            if (at > afterUtc) return at;
        }
    }

    public static DateTime MomentUtc(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        if (zone.IsAmbiguousTime(local))
            return DateTime.SpecifyKind(local - zone.GetAmbiguousTimeOffsets(local).Max(), DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }

    /// <summary>At startup: no successful backup yet, the last one is older than 24 hours, or a planned moment passed since.</summary>
    public static bool CatchUpNeeded(DateTime? lastSuccessUtc, DateTime nowUtc, TimeOnly time, TimeZoneInfo zone) =>
        lastSuccessUtc is not { } last || nowUtc - last > CatchUpAge || NextRunUtc(last, time, zone) <= nowUtc;

    /// <summary>While running: a planned moment lies after <paramref name="anchorUtc"/> (the start, the last run or the
    /// last change of the settings) and is not later than now.</summary>
    public static bool Due(DateTime anchorUtc, DateTime nowUtc, TimeOnly time, TimeZoneInfo zone) =>
        NextRunUtc(anchorUtc, time, zone) <= nowUtc;

    /// <summary>A failed automatic backup (planned or catch-up) is tried again at most this many times, before the audit line.</summary>
    public const int MaxRetries = 3;
    /// <summary>The time between a failed attempt and the next one.</summary>
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// When to try again after a failed automatic attempt that ended at <paramref name="failedUtc"/>, with
    /// <paramref name="retriesDone"/> retries already behind it (0 after the first attempt); null when the retries
    /// are used up, or when the retry would not come before the next planned backup (that one then takes over).
    /// </summary>
    public static DateTime? NextRetryUtc(int retriesDone, DateTime failedUtc, DateTime nextPlannedUtc)
    {
        if (retriesDone >= MaxRetries) return null;
        var at = failedUtc + RetryInterval;
        return at < nextPlannedUtc ? at : null;
    }

    /// <summary>A retry is still waiting: one was set, and no planned moment has come since the last attempt (a planned
    /// backup starts a new series; after switching off and on again an old retry no longer counts).</summary>
    public static bool RetryPending(DateTime? nextRetryUtc, DateTime? lastAttemptUtc, DateTime nowUtc, TimeOnly time, TimeZoneInfo zone) =>
        nextRetryUtc is not null && lastAttemptUtc is { } last && NextRunUtc(last, time, zone) > nowUtc;

    /// <summary>A waiting retry whose time has come.</summary>
    public static bool RetryDue(DateTime? nextRetryUtc, DateTime? lastAttemptUtc, DateTime nowUtc, TimeOnly time, TimeZoneInfo zone) =>
        RetryPending(nextRetryUtc, lastAttemptUtc, nowUtc, time, zone) && nextRetryUtc <= nowUtc;
}
