using HabitsApp.Api.Schedules;

namespace HabitsApp.Api.UnitTests.Schedules;

// Dates in Nov 2026: Mon 2, Mon 9, Mon 16, Wed 18, Sun 22, Mon 23. In Jun 2026: Thu 4, Sat 13.
public class ScheduleCyclesTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static readonly ScheduleSetup WeeklyFromMon2Nov = new(D(2026, 11, 2), 7);

    // ---- the cycle containing a date ----

    public static TheoryData<ScheduleSetup, DateOnly, DateOnly, DateOnly> Cycles => new()
    {
        { WeeklyFromMon2Nov, D(2026, 11, 18), D(2026, 11, 16), D(2026, 11, 22) },             // the spec's weekly example
        { new(D(2026, 6, 4), 9), D(2026, 6, 13), D(2026, 6, 13), D(2026, 6, 21) },              // the spec's 9-day example
        { WeeklyFromMon2Nov, D(2026, 11, 2), D(2026, 11, 2), D(2026, 11, 8) },                  // the anchor itself
        { WeeklyFromMon2Nov, D(2026, 11, 22), D(2026, 11, 16), D(2026, 11, 22) },               // a cycle's last day
        { WeeklyFromMon2Nov, D(2026, 11, 23), D(2026, 11, 23), D(2026, 11, 29) },               // the next cycle's first day
        { new(D(2026, 11, 2), 1), D(2026, 11, 18), D(2026, 11, 18), D(2026, 11, 18) },          // 1-day cycles
        { new(D(2028, 1, 1), 366), D(2028, 12, 31), D(2028, 1, 1), D(2028, 12, 31) },           // 366 days in a leap year
        { new(D(2028, 1, 1), 366), D(2029, 1, 1), D(2029, 1, 1), D(2030, 1, 1) },               // ...and the cycle after it
        { WeeklyFromMon2Nov, D(2026, 10, 20), D(2026, 11, 2), D(2026, 11, 8) },                 // before the anchor: first cycle
    };

    [Theory]
    [MemberData(nameof(Cycles))]
    public void CycleOn_finds_the_cycle_containing_the_date(
        ScheduleSetup setup, DateOnly date, DateOnly first, DateOnly last)
    {
        Assert.Equal(new Cycle(first, last), ScheduleCycles.CycleOn(setup, date));
    }

    // ---- a date's position in its cycle ----

    public static TheoryData<ScheduleSetup, DateOnly, int> Positions => new()
    {
        { WeeklyFromMon2Nov, D(2026, 11, 16), 0 },
        { WeeklyFromMon2Nov, D(2026, 11, 18), 2 },
        { WeeklyFromMon2Nov, D(2026, 11, 22), 6 },
        { new(D(2026, 6, 4), 9), D(2026, 6, 13), 0 },
    };

    [Theory]
    [MemberData(nameof(Positions))]
    public void DayInCycle_counts_from_0_at_the_cycle_start(ScheduleSetup setup, DateOnly date, int expected)
    {
        Assert.Equal(expected, ScheduleCycles.DayInCycle(setup, date));
    }

    [Fact]
    public void DayInCycle_is_undefined_before_the_anchor()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ScheduleCycles.DayInCycle(WeeklyFromMon2Nov, D(2026, 11, 1)));
    }

    // ---- across versions ----

    [Fact]
    public void One_version_resolves_to_its_own_cycle()
    {
        var resolved = ScheduleCycles.Resolve([WeeklyFromMon2Nov], D(2026, 11, 18));

        Assert.Equal(new ResolvedCycle(WeeklyFromMon2Nov, new(D(2026, 11, 16), D(2026, 11, 22))), resolved);
    }

    // A rename or length change mid-cycle: the new version takes over from that cycle's first day.
    [Fact]
    public void An_edit_mid_cycle_applies_from_that_cycle_and_earlier_cycles_keep_the_old_version()
    {
        var edited = new ScheduleSetup(D(2026, 11, 16), 7);
        ScheduleSetup[] versions = [WeeklyFromMon2Nov, edited];

        Assert.Equal(new ResolvedCycle(edited, new(D(2026, 11, 16), D(2026, 11, 22))),
            ScheduleCycles.Resolve(versions, D(2026, 11, 18)));
        Assert.Equal(new ResolvedCycle(WeeklyFromMon2Nov, new(D(2026, 11, 9), D(2026, 11, 15))),
            ScheduleCycles.Resolve(versions, D(2026, 11, 10)));
    }

    [Fact]
    public void A_shorter_cycle_counts_from_where_it_took_over()
    {
        var fiveDays = new ScheduleSetup(D(2026, 11, 16), 5);

        var resolved = ScheduleCycles.Resolve([WeeklyFromMon2Nov, fiveDays], D(2026, 11, 22));

        Assert.Equal(new ResolvedCycle(fiveDays, new(D(2026, 11, 21), D(2026, 11, 25))), resolved);
    }

    // Start moved later, from Mon 16 to Thu 19: Mon 16 – Wed 18 stay with the old version, cut short.
    [Fact]
    public void Moving_the_start_later_leaves_a_cut_short_cycle_on_the_old_version()
    {
        var fromThu19 = new ScheduleSetup(D(2026, 11, 19), 7);
        ScheduleSetup[] versions = [WeeklyFromMon2Nov, fromThu19];

        Assert.Equal(new ResolvedCycle(WeeklyFromMon2Nov, new(D(2026, 11, 16), D(2026, 11, 18))),
            ScheduleCycles.Resolve(versions, D(2026, 11, 17)));
        Assert.Equal(new ResolvedCycle(fromThu19, new(D(2026, 11, 19), D(2026, 11, 25))),
            ScheduleCycles.Resolve(versions, D(2026, 11, 19)));
    }

    // Start moved earlier, from Mon 16 to Sat 14: the previous cycle (Mon 9 – Sun 15) loses its last two days.
    [Fact]
    public void Moving_the_start_earlier_takes_over_the_previous_cycles_last_days()
    {
        var fromSat14 = new ScheduleSetup(D(2026, 11, 14), 7);
        ScheduleSetup[] versions = [WeeklyFromMon2Nov, fromSat14];

        Assert.Equal(new ResolvedCycle(WeeklyFromMon2Nov, new(D(2026, 11, 9), D(2026, 11, 13))),
            ScheduleCycles.Resolve(versions, D(2026, 11, 13)));
        Assert.Equal(new ResolvedCycle(fromSat14, new(D(2026, 11, 14), D(2026, 11, 20))),
            ScheduleCycles.Resolve(versions, D(2026, 11, 18)));
    }

    [Fact]
    public void Before_any_version_starts_the_earliest_versions_first_cycle_applies()
    {
        var resolved = ScheduleCycles.Resolve([WeeklyFromMon2Nov], D(2026, 10, 20));

        Assert.Equal(new ResolvedCycle(WeeklyFromMon2Nov, new(D(2026, 11, 2), D(2026, 11, 8))), resolved);
    }

    [Fact]
    public void Versions_can_be_given_in_any_order()
    {
        var edited = new ScheduleSetup(D(2026, 11, 16), 7);

        var resolved = ScheduleCycles.Resolve([edited, WeeklyFromMon2Nov], D(2026, 11, 10));

        Assert.Equal(new ResolvedCycle(WeeklyFromMon2Nov, new(D(2026, 11, 9), D(2026, 11, 15))), resolved);
    }
}
