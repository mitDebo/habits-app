namespace HabitsApp.Api.Schedules;

// What a schedule (tab) may hold. Errors are keyed by the field's name ("name", "cycleLength");
// the endpoint prefixes them with the schedule's place in the request ("schedules[1].name").
// Slice 3 stub: nothing is implemented yet, so the slice 3 tests should fail.
public static class ScheduleRules
{
    public const int MaxNameLength = 20;
    public const int MinCycleLength = 1;
    public const int MaxCycleLength = 366;
    public const int MaxActiveTabs = 5;

    // The tab's name: required, at most 20 characters (counted like HabitRules.TextLength). Expects it trimmed.
    public static IReadOnlyDictionary<string, string[]> ValidateName(string? name) =>
        throw new NotImplementedException();

    // Days per cycle: 1 to 366.
    public static IReadOnlyDictionary<string, string[]> ValidateCycleLength(int cycleLength) =>
        throw new NotImplementedException();

    // How many active tabs a user would have after a save: at most 5. Keyed "schedules".
    public static IReadOnlyDictionary<string, string[]> ValidateTabCount(int activeTabs) =>
        throw new NotImplementedException();
}
