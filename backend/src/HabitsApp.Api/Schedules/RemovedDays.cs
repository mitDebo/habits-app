namespace HabitsApp.Api.Schedules;

// A habit's removed days in a schedule: positions in the cycle (0 = its first day) where nothing is expected.
public static class RemovedDays
{
    // Sorted, each day once.
    public static List<int> Normalize(IEnumerable<int> days) => [.. days.Distinct().Order()];

    // The same removed days after the cycle's start or length changes, kept on the same days of the week:
    // each position shifts by how far the start moved (wrapping around the old cycle), then any that no longer
    // fit the new length are dropped. Sorted, each day once.
    public static List<int> Remap(IEnumerable<int> days, DateOnly fromFirst, int fromLength, DateOnly toFirst, int toLength)
    {
        var shift = toFirst.DayNumber - fromFirst.DayNumber;
        return Normalize(days
            .Select(day => Modulo(day - shift, fromLength))
            .Where(day => day < toLength));
    }

    // Always 0 … length − 1, also for negative numbers (C#'s % keeps the sign: -1 % 7 is -1).
    private static int Modulo(int value, int length) => (value % length + length) % length;
}
