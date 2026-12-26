using System.Diagnostics;
using System.Globalization;
using HabitsApp.Api.Habits;
using HabitsApp.Api.Outcomes;

namespace HabitsApp.Api.Recording;

// What a recorded value may hold, checked against the habit's current settings. The value has already been read
// for the habit's kind. Errors are keyed by the value's field: "toggled", "number" or "emoji".
public static class ResultRules
{
    public static IReadOnlyDictionary<string, string[]> Validate(HabitSettings settings, ResultValue value) =>
        (settings, value) switch
        {
            (ToggleSettings, ToggleValue toggle) => toggle.Toggled
                ? ValidationError.None
                : ValidationError.On("toggled", "A toggle can only be recorded as toggled; to undo it, clear the day."),
            (NumberSettings number, NumberValue recorded) => ValidateNumber(number, recorded.Number),
            (ChoiceSettings choice, ChoiceValue recorded) => choice.Options.Any(o => o.Emoji == recorded.Emoji)
                ? ValidationError.None
                : ValidationError.On("emoji", "The emoji must be one of the habit's options."),
            _ => throw new UnreachableException($"A {value.GetType().Name} isn't a value for {settings.GetType().Name}."),
        };

    // Inside min and max (both included, each optional), and on a step: steps count from min, or from 0 without one.
    // decimal keeps this exact (0.1 + 0.2 is 0.3).
    private static IReadOnlyDictionary<string, string[]> ValidateNumber(NumberSettings settings, decimal number)
    {
        if (settings.Min is { } min && number < min)
            return ValidationError.On("number", $"The number can't be below {Text(min)}.");
        if (settings.Max is { } max && number > max)
            return ValidationError.On("number", $"The number can't be above {Text(max)}.");

        var from = settings.Min ?? 0m;
        if ((number - from) % settings.Step != 0m)
            return ValidationError.On("number", $"The number must be a step of {Text(settings.Step)} from {Text(from)}.");

        return ValidationError.None;
    }

    private static string Text(decimal value) => value.ToString(CultureInfo.InvariantCulture);
}
