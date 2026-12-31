using System.Globalization;
using Audorix.Ruentis.Domain;
using Audorix.Ruentis.Domain.Recurring;

namespace Audorix.Ruentis.UnitTests;

/// <summary>When recurring tasks are due (Phase 174), above all around the change of the clocks.</summary>
public sealed class RecurrenceRuleTests
{
    private const string Madrid = "Europe/Madrid"; // 2027: forward on 28 March at 2:00, back on 31 October at 3:00.

    private static DateTimeOffset Utc(string text) => DateTimeOffset.Parse(text + "Z", CultureInfo.InvariantCulture);

    private static RecurrenceRule Daily(string time, string zone = Madrid) =>
        RecurrenceRule.Create(RecurrenceFrequency.Daily, null, null, TimeOnly.Parse(time, CultureInfo.InvariantCulture), zone);

    private static string[] Next(RecurrenceRule rule, string after, int count)
    {
        var times = new List<string>();
        for (var at = Utc(after); times.Count < count;)
        {
            at = rule.NextAfter(at)!.Value;
            times.Add(at.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }

        return [.. times];
    }

    [Fact]
    public void The_local_time_stays_when_the_clocks_change()
    {
        Assert.Equal(["2027-03-27 08:00", "2027-03-28 07:00", "2027-03-29 07:00"], Next(Daily("09:00"), "2027-03-27T00:00", 3));
        Assert.Equal(["2027-10-30 07:00", "2027-10-31 08:00", "2027-11-01 08:00"], Next(Daily("09:00"), "2027-10-30T00:00", 3));
    }

    [Fact]
    public void A_skipped_time_moves_to_the_first_moment_after_it_and_a_repeated_one_counts_once()
    {
        // 2:30 does not exist on 28 March: 3:00 summer time is 1:00 UTC.
        Assert.Equal(["2027-03-27 01:30", "2027-03-28 01:00", "2027-03-29 00:30"], Next(Daily("02:30"), "2027-03-27T00:00", 3));
        // 2:30 comes twice on 31 October: only the first, at 0:30 UTC.
        Assert.Equal(["2027-10-30 00:30", "2027-10-31 00:30", "2027-11-01 01:30"], Next(Daily("02:30"), "2027-10-30T00:00", 3));
        // In Beirut the change is at midnight, on 28 March: 0:00 is skipped, and 1:00 summer time is 22:00 UTC.
        Assert.Equal(["2027-03-26 22:00", "2027-03-27 22:00", "2027-03-28 21:00"], Next(Daily("00:00", "Asia/Beirut"), "2027-03-26T00:00", 3));
    }

    [Fact]
    public void Weeks_and_months_follow_the_local_calendar()
    {
        var weekly = RecurrenceRule.Create(RecurrenceFrequency.Weekly, [DayOfWeek.Monday, DayOfWeek.Friday, DayOfWeek.Monday], 7, new TimeOnly(0, 30), "Asia/Tokyo");
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Friday], weekly.Days);
        Assert.Equal(0, weekly.DayOfMonth);
        Assert.Equal(["2027-01-03 15:30", "2027-01-07 15:30", "2027-01-10 15:30"], Next(weekly, "2027-01-03T00:00", 3)); // Monday in Tokyo is Sunday in UTC.

        var monthly = RecurrenceRule.Create(RecurrenceFrequency.Monthly, null, 31, new TimeOnly(12, 0), "UTC");
        Assert.Equal(["2028-01-31 12:00", "2028-02-29 12:00", "2028-03-31 12:00", "2028-04-30 12:00"], Next(monthly, "2028-01-31T11:59", 4));
    }

    [Fact]
    public void Only_the_last_missed_time_counts()
    {
        var rule = Daily("09:00", "UTC");
        Assert.Equal(Utc("2027-01-05T09:00"), rule.LatestUntil(Utc("2027-01-05T09:00"), Utc("2027-01-02T09:00")));
        Assert.Equal(Utc("2027-01-04T09:00"), rule.LatestUntil(Utc("2027-01-05T08:59"), Utc("2027-01-02T09:00")));
        Assert.Equal(Utc("2030-01-05T09:00"), rule.LatestUntil(Utc("2030-01-05T10:00"), Utc("2027-01-02T09:00")));
        var monthly = RecurrenceRule.Create(RecurrenceFrequency.Monthly, null, 6, new TimeOnly(9, 0), "UTC");
        Assert.Equal(Utc("2029-12-06T09:00"), monthly.LatestUntil(Utc("2030-01-05T10:00"), Utc("2027-01-06T09:00")));
        Assert.Equal(Utc("2027-01-02T09:00"), rule.LatestUntil(Utc("2027-01-02T09:00"), Utc("2027-01-02T09:00")));
    }

    [Fact]
    public void Incomplete_rules_are_refused()
    {
        var nine = new TimeOnly(9, 0);
        Assert.Equal("time_zone_invalid", Assert.Throws<DomainRuleException>(() => Daily("09:00", "Mars/Base")).Code);
        Assert.Equal("recurrence_invalid", Assert.Throws<DomainRuleException>(() => RecurrenceRule.Create(RecurrenceFrequency.Weekly, [], null, nine, Madrid)).Code);
        Assert.Equal("recurrence_invalid", Assert.Throws<DomainRuleException>(() => RecurrenceRule.Create(RecurrenceFrequency.Monthly, null, 32, nine, Madrid)).Code);
        Assert.Equal("recurrence_invalid", Assert.Throws<DomainRuleException>(() => RecurrenceRule.Create((RecurrenceFrequency)9, null, 1, nine, Madrid)).Code);
    }

    [Fact]
    public void Going_on_after_a_pause_makes_up_for_nothing()
    {
        var task = RecurringTask.ForMessage(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, "Hi", [], Daily("09:00", "UTC"), Utc("2027-01-01T10:00"));
        Assert.Equal(Utc("2027-01-02T09:00"), task.NextRunAtUtc);
        task.Pause();
        task.Change("Hello", [], Daily("08:00", "UTC"), Utc("2027-01-03T10:00"));
        Assert.True(task.IsPaused);
        task.Resume(Utc("2027-01-10T10:00"));
        Assert.Equal((false, Utc("2027-01-11T08:00")), (task.IsPaused, task.NextRunAtUtc));
    }
}
