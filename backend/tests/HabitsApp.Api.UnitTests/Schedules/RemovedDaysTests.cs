using HabitsApp.Api.Schedules;

namespace HabitsApp.Api.UnitTests.Schedules;

// Removed days are positions in a cycle (0 = its first day). When a schedule's start moves or its length changes,
// RemovedDays.Remap keeps them on the same days of the week: positions shift by how far the start moved (wrapping
// around the old cycle), then any that no longer fit the new length are dropped.
// Dates in Nov 2026: Sat 14, Mon 16, Tue 17, Wed 18, Mon 23.
public class RemovedDaysTests
{
    private static DateOnly D(int year, int month, int day) => new(year, month, day);

    private static readonly DateOnly Mon16 = D(2026, 11, 16);

    // ---- normalizing what was sent ----

    [Theory]
    [InlineData(new[] { 6, 5, 6 }, new[] { 5, 6 })]   // duplicates collapsed, sorted
    [InlineData(new[] { 3, 1, 2 }, new[] { 1, 2, 3 })]
    [InlineData(new int[0], new int[0])]
    public void Normalize_sorts_and_collapses_duplicates(int[] days, int[] expected)
    {
        Assert.Equal(expected, RemovedDays.Normalize(days));
    }

    // ---- re-mapping when the start or length changes ----

    public static TheoryData<int[], DateOnly, int, DateOnly, int, int[]> Remaps => new()
    {
        // days,             from: first, length,  to: first, length,   expected
        { [2],               Mon16, 7,             Mon16, 7,             [2] },          // nothing changed
        { [2],               Mon16, 7,             D(2026, 11, 17), 7,   [1] },          // start a day later: Wed stays Wed
        { [0],               Mon16, 7,             D(2026, 11, 17), 7,   [6] },          // ...and Mon wraps to the end
        { [0, 2],            Mon16, 7,             D(2026, 11, 17), 7,   [1, 6] },       // ...sorted
        { [2],               Mon16, 7,             D(2026, 11, 14), 7,   [4] },          // start 2 days earlier: Sat is 0, Wed is 4
        { [6],               Mon16, 7,             D(2026, 11, 14), 7,   [1] },          // ...and Sun wraps to 1
        { [2],               Mon16, 7,             D(2026, 11, 23), 7,   [2] },          // a whole cycle later: no change
        { [1, 5, 6],         Mon16, 7,             Mon16, 5,             [1] },          // shortened: 5 and 6 no longer fit
        { [1, 4],            Mon16, 5,             Mon16, 7,             [1, 4] },       // lengthened: all kept
        { [0, 2],            Mon16, 7,             D(2026, 11, 17), 5,   [1] },          // later and shorter: {6, 1}, then 6 drops
        { [0],               Mon16, 1,             D(2026, 11, 17), 1,   [0] },          // 1-day cycles: the only day stays
        { new int[0],        Mon16, 7,             D(2026, 11, 17), 5,   new int[0] },   // nothing removed stays nothing
    };

    [Theory]
    [MemberData(nameof(Remaps))]
    public void Remap_keeps_removed_days_on_the_same_days_of_the_week(
        int[] days, DateOnly fromFirst, int fromLength, DateOnly toFirst, int toLength, int[] expected)
    {
        Assert.Equal(expected, RemovedDays.Remap(days, fromFirst, fromLength, toFirst, toLength));
    }
}
