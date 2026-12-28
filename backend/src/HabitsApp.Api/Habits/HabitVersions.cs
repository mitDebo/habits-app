namespace HabitsApp.Api.Habits;

// Which version of a habit a cycle uses: the newest one created before the cycle ended. A cycle ends at midnight
// after its last day, in the profile's time zone. So a finished cycle keeps the version it had, and the current
// cycle (not ended yet) uses the newest.
public static class HabitVersions
{
    // Midnight after the cycle's last day in the time zone, as a moment (daylight saving time included).
    public static DateTimeOffset CycleEnd(DateOnly lastDay, string timeZone)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
        var midnight = lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, zone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    // The version a cycle ending on lastDay uses. A cycle that ended before every version (it can't have held the
    // habit, but the screen still needs something to show) gets the first.
    public static Habit ForCycle(IEnumerable<Habit> versions, DateOnly lastDay, string timeZone)
    {
        var all = versions.ToList();
        if (all.Count == 0)
            throw new ArgumentException("A habit has at least one version.", nameof(versions));

        var end = CycleEnd(lastDay, timeZone);
        return all.Where(v => v.CreatedAt < end).MaxBy(v => v.CreatedAt) ?? all.MinBy(v => v.CreatedAt)!;
    }
}
