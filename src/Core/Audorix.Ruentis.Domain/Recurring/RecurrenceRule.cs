namespace Audorix.Ruentis.Domain.Recurring;

public enum RecurrenceFrequency
{
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
}

/// <summary>
/// When something repeats (Phase 174, ADR-075): at a time of day in a named time zone, so 9:00 stays 9:00 when the clocks
/// change. A time that the change skips becomes the first moment after it; one that comes twice counts once, the first time.
/// </summary>
public sealed record RecurrenceRule
{
    public const int TimeZoneMaxLength = 64;

    /// <summary>For storage; use <see cref="Create"/>.</summary>
    private RecurrenceRule(RecurrenceFrequency frequency, int weekdays, int dayOfMonth, int minuteOfDay, string timeZone) =>
        (Frequency, Weekdays, DayOfMonth, MinuteOfDay, TimeZone) = (frequency, weekdays, dayOfMonth, minuteOfDay, timeZone);

    public RecurrenceFrequency Frequency { get; private init; }

    /// <summary>Weekly: one bit for each <see cref="DayOfWeek"/>, Sunday first. Otherwise 0.</summary>
    public int Weekdays { get; private init; }

    /// <summary>Monthly: 1 to 31. A shorter month uses its last day. Otherwise 0.</summary>
    public int DayOfMonth { get; private init; }

    public int MinuteOfDay { get; private init; }

    public string TimeZone { get; private init; }

    public TimeOnly Time => new(MinuteOfDay / 60, MinuteOfDay % 60);

    public IReadOnlyList<DayOfWeek> Days => Enum.GetValues<DayOfWeek>().Where(Includes).ToList();

    public static RecurrenceRule Create(RecurrenceFrequency frequency, IEnumerable<DayOfWeek>? weekdays, int? dayOfMonth, TimeOnly time, string? timeZone)
    {
        var zone = timeZone?.Trim() ?? string.Empty;
        if (zone.Length is 0 or > TimeZoneMaxLength || !TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _))
        {
            throw new DomainRuleException("time_zone_invalid", "Choose a time zone, for example Europe/Madrid.");
        }

        var days = frequency == RecurrenceFrequency.Weekly ? (weekdays ?? []).Where(Enum.IsDefined).Aggregate(0, (all, day) => all | (1 << (int)day)) : 0;
        var day = frequency == RecurrenceFrequency.Monthly ? dayOfMonth ?? 0 : 0;
        if (!Enum.IsDefined(frequency) || (frequency == RecurrenceFrequency.Weekly && days == 0) || (frequency == RecurrenceFrequency.Monthly && day is < 1 or > 31))
        {
            throw new DomainRuleException("recurrence_invalid", "Choose the days on which it repeats.");
        }

        return new RecurrenceRule(frequency, days, day, (time.Hour * 60) + time.Minute, zone);
    }

    /// <summary>The first time after this moment; null when this computer does not know the time zone.</summary>
    public DateTimeOffset? NextAfter(DateTimeOffset moment)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone))
        {
            return null;
        }

        // One day earlier: a time moved past midnight by a change of the clocks belongs to the day before.
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(moment, zone).DateTime).AddDays(-1);
        while (true)
        {
            if (IsOn(date) && ToUtc(date.ToDateTime(Time), zone) is var at && at > moment)
            {
                return at;
            }

            date = date.AddDays(1);
        }
    }

    /// <summary>The last time that is not after <paramref name="moment"/>, starting with one that was due already.</summary>
    public DateTimeOffset LatestUntil(DateTimeOffset moment, DateTimeOffset due)
    {
        // Close to the end already: a server that was off for a year must not count every day.
        var latest = moment - due > TimeSpan.FromDays(70) ? moment.AddDays(-63) : due;
        var found = due;
        while (NextAfter(latest) is { } next && next <= moment)
        {
            found = latest = next;
        }

        return found;
    }

    private bool Includes(DayOfWeek day) => (Weekdays & (1 << (int)day)) != 0;

    private bool IsOn(DateOnly date) => Frequency switch
    {
        RecurrenceFrequency.Weekly => Includes(date.DayOfWeek),
        RecurrenceFrequency.Monthly => date.Day == Math.Min(DayOfMonth, DateTime.DaysInMonth(date.Year, date.Month)),
        _ => true,
    };

    private static DateTimeOffset ToUtc(DateTime local, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }
}
