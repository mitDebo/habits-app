namespace HabitsApp.Api.Schedules;

// One schedule version's cycle shape: cycles of CycleLength days, anchored on EffectiveFrom.
public sealed record ScheduleSetup(
    DateOnly EffectiveFrom,
    int CycleLength
);

// A cycle's first and last day, both included.
public readonly record struct Cycle(
    DateOnly First,
    DateOnly Last
);

// The version that applies on a day, and the cycle that day falls in.
public sealed record ResolvedCycle(
    ScheduleSetup Version,
    Cycle Cycle
);

// Cycle arithmetic for repeating schedules. For a date D, anchor A and length L:
// days = D − A, cycle start = A + (days / L) × L, day in cycle = days mod L.
public static class ScheduleCycles
{
    // The cycle containing the date. Before the anchor (a schedule that hasn't started) it's the first cycle.
    public static Cycle CycleOn(ScheduleSetup setup, DateOnly date)
    {
        if (date < setup.EffectiveFrom)
            return FirstCycle(setup);

        // Integer division rounds down on purpose: whole cycles since the anchor (days is never negative here).
        var days = DaysSinceAnchor(setup, date);
        var first = setup.EffectiveFrom.AddDays(days / setup.CycleLength * setup.CycleLength);
        return new Cycle(first, first.AddDays(setup.CycleLength - 1));
    }

    // The date's position in its cycle, 0 = the first day. Only for dates on or after the anchor.
    public static int DayInCycle(ScheduleSetup setup, DateOnly date)
    {
        if (date < setup.EffectiveFrom)
            throw new ArgumentOutOfRangeException(nameof(date), date, "The schedule hasn't started on this date.");

        return DaysSinceAnchor(setup, date) % setup.CycleLength;
    }

    // Across a schedule's versions: the one in effect on the date (the latest EffectiveFrom on or before it,
    // or the earliest version if none has started yet), and the date's cycle under it. A cycle ends early
    // (cut short) where the next version takes over.
    public static ResolvedCycle Resolve(IReadOnlyList<ScheduleSetup> versions, DateOnly date)
    {
        if (versions.Count == 0)
            throw new ArgumentException("A schedule has at least one version.", nameof(versions));

        var ordered = versions.OrderBy(v => v.EffectiveFrom).ToList();
        var index = Math.Max(0, ordered.FindLastIndex(v => v.EffectiveFrom <= date));
        var version = ordered[index];
        var cycle = CycleOn(version, date);

        // Cut short where the next version takes over (the start was moved).
        if (index + 1 < ordered.Count && cycle.Last >= ordered[index + 1].EffectiveFrom)
            cycle = cycle with { Last = ordered[index + 1].EffectiveFrom.AddDays(-1) };

        return new ResolvedCycle(version, cycle);
    }

    private static Cycle FirstCycle(ScheduleSetup setup) =>
        new(setup.EffectiveFrom, setup.EffectiveFrom.AddDays(setup.CycleLength - 1));

    private static int DaysSinceAnchor(ScheduleSetup setup, DateOnly date) =>
        date.DayNumber - setup.EffectiveFrom.DayNumber;
}
