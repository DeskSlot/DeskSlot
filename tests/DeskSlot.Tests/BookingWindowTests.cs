using DeskSlot.Core;

namespace DeskSlot.Tests;

/// <summary>
/// The booking window as a combination: days = MaxWeeksAhead × 7 − MinDaysAhead + 1, in calendar days.
/// 0 or less is an error, 1 to 6 needs confirmation, 7 or more is fine.
/// </summary>
public class BookingWindowTests
{
    private static SchedulingOptions With(int minDays, int maxWeeks)
    {
        var o = SchedulingOptions.Standard();
        o.MinDaysAhead = minDays;
        o.MaxWeeksAhead = maxWeeks;
        return o;
    }

    [Theory]
    [InlineData(14, 1, -6)]
    [InlineData(8, 1, 0)]
    [InlineData(7, 1, 1)]
    [InlineData(2, 1, 6)]
    [InlineData(1, 1, 7)]
    [InlineData(0, 1, 8)]
    [InlineData(1, 9, 63)]
    [InlineData(0, 26, 183)]
    [InlineData(14, 26, 169)]
    [InlineData(14, 2, 1)]
    public void The_number_of_days_counts_both_ends(int minDays, int maxWeeks, int days) =>
        Assert.Equal(days, BookingWindow.Days(With(minDays, maxWeeks)));

    [Fact]
    public void The_window_and_the_count_agree()
    {
        var today = new DateOnly(2026, 10, 31);
        foreach (var (min, weeks) in new[] { (1, 9), (7, 1), (0, 26), (14, 26), (2, 1) })
        {
            var o = With(min, weeks);
            var (from, to) = BookingWindow.For(today, o);
            Assert.Equal(BookingWindow.Days(o), to.DayNumber - from.DayNumber + 1);
            // SlotGenerator uses the same window: the first and last day of the window are in, the days around them out.
            var around = Enumerable.Range(-3, 7).SelectMany(i => new[] { from.AddDays(i), to.AddDays(i) }).Where(d => d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));
            foreach (var d in around) Assert.Equal(d >= from && d <= to, SlotGenerator.IsBookableDay(d, today, o));
        }
    }

    [Fact]
    public void Fourteen_days_with_one_week_is_refused_with_both_values()
    {
        var errors = RulesValidator.Validate(With(14, 1));
        var e = Assert.Single(errors);
        Assert.Equal("Maximaal weken vooruit (1 week, dus 7 dagen) is korter dan Minimaal dagen vooruit (14). Er zou dan niets te boeken zijn.", e);
        Assert.True(BookingWindow.IsEmpty(With(14, 1)));
        Assert.Equal("Maximaal weken vooruit (2 weken, dus 14 dagen) is korter dan Minimaal dagen vooruit (15). Er zou dan niets te boeken zijn.", BookingWindowTexts.Empty(With(15, 2)));
    }

    [Theory]
    [InlineData(8, 1)]
    [InlineData(14, 1)]
    public void An_empty_window_is_an_error(int minDays, int maxWeeks) =>
        Assert.Contains(RulesValidator.Validate(With(minDays, maxWeeks)), m => m.Contains("Er zou dan niets te boeken zijn."));

    [Theory]
    [InlineData(7, 1, true)]    // 1 day
    [InlineData(2, 1, true)]    // 6 days: the last one that warns
    [InlineData(1, 1, false)]   // 7 days: the first one without a warning
    [InlineData(1, 9, false)]   // the defaults
    [InlineData(0, 26, false)]
    [InlineData(14, 26, false)]
    [InlineData(14, 2, true)]   // 1 day
    [InlineData(14, 1, false)]  // empty: an error, not a warning
    public void Only_one_to_six_days_ask_for_confirmation(int minDays, int maxWeeks, bool warn)
    {
        var o = With(minDays, maxWeeks);
        Assert.Equal(warn, BookingWindow.IsShort(o));
        if (warn || BookingWindow.Days(o) >= BookingWindow.ShortWarningDays) Assert.Empty(RulesValidator.Validate(o));
    }

    [Fact]
    public void The_threshold_is_seven_days() => Assert.Equal(7, BookingWindow.ShortWarningDays);

    [Fact]
    public void The_warning_names_the_number_of_days_and_the_first_and_last_day()
    {
        var saturday = new DateOnly(2026, 10, 31);
        Assert.Equal("Met deze waarden kunnen gebruikers maar 3 dagen vooruit kiezen (van donderdag 5 november 2026 tot en met zaterdag 7 november 2026). Is dat de bedoeling?",
            BookingWindowTexts.Short(With(5, 1), saturday));
        Assert.Equal("Met deze waarden kunnen gebruikers maar 1 dag vooruit kiezen (zaterdag 7 november 2026). Is dat de bedoeling?",
            BookingWindowTexts.Short(With(7, 1), saturday));
    }

    [Fact]
    public void A_value_out_of_range_gives_only_its_own_message()
    {
        var e = Assert.Single(RulesValidator.Validate(With(20, 1)));
        Assert.Equal("Minimaal dagen vooruit moet tussen 0 en 14 liggen.", e);
        e = Assert.Single(RulesValidator.Validate(With(14, 0)));
        Assert.Equal("Maximaal weken vooruit moet tussen 1 en 26 liggen.", e);
    }
}
