using HabitsApp.Api.Habits;

namespace HabitsApp.Api.UnitTests.Habits;

// Which version of a habit a cycle uses: the newest one created before the cycle ended. A cycle ends at midnight
// after its last day, in the profile's time zone (so the cut-off moves with daylight saving time).
// New York is UTC−5 in November (EST) and UTC−4 from 8 Mar 2026 (EDT).
public class HabitVersionsTests
{
    private const string NewYork = "America/New_York";
    private static readonly DateOnly Sun15Nov = new(2026, 11, 15);

    // The cut-off for a cycle ending Sun 15 Nov in New York: midnight Mon 16, which is 05:00 UTC.
    private static readonly DateTimeOffset Midnight = new(2026, 11, 16, 5, 0, 0, TimeSpan.Zero);

    private static Habit Version(string name, DateTimeOffset createdAt) => new()
    {
        Id = Guid.NewGuid(),
        Kind = "toggle",
        Name = name,
        Settings = """{"mark":"✓"}""",
        CreatedAt = createdAt,
    };

    private static string UsedBy(DateOnly cycleLastDay, string timeZone, params Habit[] versions) =>
        HabitVersions.ForCycle(versions, cycleLastDay, timeZone).Name;

    // ---- the cut-off ----

    [Theory]
    [InlineData(2026, 11, 15, NewYork, "2026-11-16T05:00:00Z")]             // EST: midnight is 05:00 UTC
    [InlineData(2026, 3, 8, NewYork, "2026-03-09T04:00:00Z")]               // the day DST starts: EDT from then on
    [InlineData(2026, 11, 15, "Europe/London", "2026-11-16T00:00:00Z")]
    [InlineData(2026, 11, 15, "Asia/Tokyo", "2026-11-15T15:00:00Z")]        // ahead of UTC: the day before, in UTC
    public void A_cycle_ends_at_midnight_after_its_last_day_in_the_profiles_time_zone(
        int year, int month, int day, string timeZone, string expectedUtc)
    {
        Assert.Equal(DateTimeOffset.Parse(expectedUtc), HabitVersions.CycleEnd(new DateOnly(year, month, day), timeZone));
    }

    // ---- choosing the version ----

    [Fact]
    public void A_habit_with_one_version_always_uses_it()
    {
        Assert.Equal("v1", UsedBy(Sun15Nov, NewYork, Version("v1", Midnight.AddDays(-30))));
    }

    [Fact]
    public void A_version_created_before_the_cycle_ended_is_used()
    {
        Assert.Equal("v2", UsedBy(Sun15Nov, NewYork,
            Version("v1", Midnight.AddDays(-30)),
            Version("v2", Midnight.AddMinutes(-30))));
    }

    // Created at the stroke of midnight isn't before the cycle ended.
    [Fact]
    public void A_version_created_at_midnight_belongs_to_the_next_cycle()
    {
        Assert.Equal("v1", UsedBy(Sun15Nov, NewYork,
            Version("v1", Midnight.AddDays(-30)),
            Version("v2", Midnight)));
    }

    [Fact]
    public void A_version_created_after_the_cycle_ended_is_not_used()
    {
        Assert.Equal("v1", UsedBy(Sun15Nov, NewYork,
            Version("v1", Midnight.AddDays(-30)),
            Version("v2", Midnight.AddDays(2))));
    }

    // Of several created before the end, the newest; any order in.
    [Fact]
    public void Of_several_before_the_end_the_newest_is_used()
    {
        Assert.Equal("v2", UsedBy(Sun15Nov, NewYork,
            Version("v3", Midnight.AddDays(3)),
            Version("v1", Midnight.AddDays(-30)),
            Version("v2", Midnight.AddDays(-2))));
    }

    // A cycle that ended before the habit's first version existed (it can't have used it, but the screen still
    // needs something to show): the first version.
    [Fact]
    public void A_cycle_before_every_version_uses_the_first()
    {
        Assert.Equal("v1", UsedBy(Sun15Nov, NewYork,
            Version("v2", Midnight.AddDays(5)),
            Version("v1", Midnight.AddDays(1))));
    }

    [Fact]
    public void A_habit_without_versions_is_a_bug()
    {
        Assert.ThrowsAny<Exception>(() => HabitVersions.ForCycle([], Sun15Nov, NewYork));
    }
}
