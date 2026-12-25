using HabitsApp.Api.Habits;
using HabitsApp.Api.Outcomes;

namespace HabitsApp.Api.Schedules;

// What a schedule may hold. Errors are keyed by the field's name ("name", "cycleLength");
// the endpoint prefixes them with the schedule's place in the request ("schedules[1].name").
public static class ScheduleRules
{
    public const int MaxNameLength = 20;
    public const int MinCycleLength = 1;
    public const int MaxCycleLength = 366;
    public const int MaxActiveSchedules = 5;

    // The schedule's name: required, at most 20 characters (counted like HabitRules.TextLength). Expects it trimmed.
    public static IReadOnlyDictionary<string, string[]> ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return ValidationError.On("name", "A name is required.");
        if (HabitRules.TextLength(name) > MaxNameLength)
            return ValidationError.On("name", $"A name can be at most {MaxNameLength} characters.");
        return ValidationError.None;
    }

    // Days per cycle: 1 to 366.
    public static IReadOnlyDictionary<string, string[]> ValidateCycleLength(int cycleLength) =>
        cycleLength is >= MinCycleLength and <= MaxCycleLength
            ? ValidationError.None
            : ValidationError.On("cycleLength", $"A cycle is {MinCycleLength} to {MaxCycleLength} days long.");

    // A habit's removed days: positions inside the cycle, 0 to cycleLength − 1. Any number of them, every day included.
    // One error however many are out of range.
    public static IReadOnlyDictionary<string, string[]> ValidateRemovedDays(IEnumerable<int> days, int cycleLength) =>
        days.All(day => day >= 0 && day < cycleLength)
            ? ValidationError.None
            : ValidationError.On("removedDays", $"Removed days are positions in the cycle, 0 to {cycleLength - 1}.");

    // How many active schedules a user would have after a save: at most 5. Keyed "schedules".
    public static IReadOnlyDictionary<string, string[]> ValidateScheduleCount(int activeSchedules) =>
        activeSchedules <= MaxActiveSchedules
            ? ValidationError.None
            : ValidationError.On("schedules", $"You can have at most {MaxActiveSchedules} schedules.");
}
