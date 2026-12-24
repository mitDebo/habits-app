using HabitsApp.Api.Habits;

namespace HabitsApp.Api.Schedules;

// What a schedule may hold. Errors are keyed by the field's name ("name", "cycleLength");
// the endpoint prefixes them with the schedule's place in the request ("schedules[1].name").
public static class ScheduleRules
{
    public const int MaxNameLength = 20;
    public const int MinCycleLength = 1;
    public const int MaxCycleLength = 366;
    public const int MaxActiveSchedules = 5;

    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    // The schedule's name: required, at most 20 characters (counted like HabitRules.TextLength). Expects it trimmed.
    public static IReadOnlyDictionary<string, string[]> ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return Error("name", "A name is required.");
        if (HabitRules.TextLength(name) > MaxNameLength)
            return Error("name", $"A name can be at most {MaxNameLength} characters.");
        return NoErrors;
    }

    // Days per cycle: 1 to 366.
    public static IReadOnlyDictionary<string, string[]> ValidateCycleLength(int cycleLength) =>
        cycleLength is >= MinCycleLength and <= MaxCycleLength
            ? NoErrors
            : Error("cycleLength", $"A cycle is {MinCycleLength} to {MaxCycleLength} days long.");

    // How many active schedules a user would have after a save: at most 5. Keyed "schedules".
    public static IReadOnlyDictionary<string, string[]> ValidateScheduleCount(int activeSchedules) =>
        activeSchedules <= MaxActiveSchedules
            ? NoErrors
            : Error("schedules", $"You can have at most {MaxActiveSchedules} schedules.");

    private static Dictionary<string, string[]> Error(string field, string message) => new() { [field] = [message] };
}
