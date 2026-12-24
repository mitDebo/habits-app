namespace HabitsApp.Api.Schedules;

// One schedule version's cycle shape: cycles of CycleLength days, anchored on EffectiveFrom.
public sealed record ScheduleSetup(DateOnly EffectiveFrom, int CycleLength);

// A cycle's first and last day, both included.
public readonly record struct Cycle(DateOnly First, DateOnly Last);

// The version that applies on a day, and the cycle that day falls in.
public sealed record ResolvedCycle(ScheduleSetup Version, Cycle Cycle);

// Cycle arithmetic for repeating schedules. For a date D, anchor A and length L:
// days = D − A, cycle start = A + (days / L) × L, day in cycle = days mod L.
// Slice 3 stub: nothing is implemented yet, so the slice 3 tests should fail.
public static class ScheduleCycles
{
    // The cycle containing the date. Before the anchor (a schedule that hasn't started) it's the first cycle.
    public static Cycle CycleOn(ScheduleSetup setup, DateOnly date) => throw new NotImplementedException();

    // The date's position in its cycle, 0 = the first day. Only for dates on or after the anchor.
    public static int DayInCycle(ScheduleSetup setup, DateOnly date) => throw new NotImplementedException();

    // Across a schedule's versions: the one in effect on the date (the latest EffectiveFrom on or before it,
    // or the earliest version if none has started yet), and the date's cycle under it. A cycle ends early
    // (cut short) where the next version takes over.
    public static ResolvedCycle Resolve(IReadOnlyList<ScheduleSetup> versions, DateOnly date) =>
        throw new NotImplementedException();
}
