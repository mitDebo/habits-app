using System.Globalization;

namespace HabitsApp.Api.Habits;

// What a habit may hold. Errors are keyed by the field's path in the API
// ("name", "settings.mark", "settings.options[1].emoji"), ready for a 400.
public static class HabitRules
{
    public const int MaxNameLength = 15;
    public const int MaxUnitLength = 15;
    public const int MaxLabelLength = 15;
    public const int MaxStepDecimals = 10;

    // Every kind, in the order the app offers them. Feeds the "kind" check constraint.
    public static IReadOnlyList<string> Kinds { get; } = ["toggle", "number", "choice"];

    // The marks a toggle may use: a check, or a cross ("crossed off", not "missed").
    public static IReadOnlyList<string> ToggleMarks { get; } = ["✓", "✗"];

    // How a number is recorded; the first is the default.
    public static IReadOnlyList<string> NumberShows { get; } = ["entry", "dial", "slider"];

    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    // Length as a person counts it: one emoji (even 👨‍👩‍👧 or 👍🏽) is one character.
    // .NET's text elements are Unicode extended grapheme clusters, which group skin tones,
    // zero-width-joiner sequences, flags and combining accents into one character.
    public static int TextLength(string text) => new StringInfo(text).LengthInTextElements;

    // True for exactly one emoji (with any skin tone, joiners, flags or keycaps), nothing else.
    public static bool IsSingleEmoji(string? text) => throw new NotImplementedException();

    // The habit's name: required, at most 15 characters. Expects it already trimmed.
    public static IReadOnlyDictionary<string, string[]> ValidateName(string? name)
    {
        if (string.IsNullOrEmpty(name))
            return Error("name", "A name is required.");
        if (TextLength(name) > MaxNameLength)
            return Error("name", $"A name can be at most {MaxNameLength} characters.");
        return NoErrors;
    }

    // The kind's settings. Expects text already trimmed (blank optional text = null).
    public static IReadOnlyDictionary<string, string[]> ValidateSettings(HabitSettings settings) => settings switch
    {
        ToggleSettings toggle => ValidateToggle(toggle),
        NumberSettings number => ValidateNumber(number),
        ChoiceSettings => throw new NotImplementedException(),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.GetType().Name, "Unknown settings."),
    };

    private static IReadOnlyDictionary<string, string[]> ValidateToggle(ToggleSettings toggle) =>
        ToggleMarks.Contains(toggle.Mark)
            ? NoErrors
            : Error("settings.mark", "The mark must be ✓ or ✗.");

    private static IReadOnlyDictionary<string, string[]> ValidateNumber(NumberSettings number)
    {
        var errors = new Dictionary<string, string[]>();
        var bothEnds = number.Min is not null && number.Max is not null;

        if (number.Step <= 0)
            errors["settings.step"] = ["The step must be more than 0."];
        else if (decimal.Round(number.Step, MaxStepDecimals) != number.Step)
            errors["settings.step"] = [$"The step can have at most {MaxStepDecimals} decimal places."];

        if (number.Min is { } min && number.Max is { } max && min >= max)
            errors["settings.max"] = ["The max must be above the min."];

        if (number.Unit is { } unit && TextLength(unit) > MaxUnitLength)
            errors["settings.unit"] = [$"A unit can be at most {MaxUnitLength} characters."];

        CheckLabel(errors, "settings.minLabel", number.MinLabel, bothEnds);
        CheckLabel(errors, "settings.maxLabel", number.MaxLabel, bothEnds);

        if (!NumberShows.Contains(number.Show))
            errors["settings.show"] = ["Show must be entry, dial or slider."];
        else if (number.Show == "slider" && !bothEnds)
            errors["settings.show"] = ["A slider needs both a min and a max."];

        return errors;
    }

    // End labels ("Awful" … "Great") only make sense when the number has both ends.
    private static void CheckLabel(Dictionary<string, string[]> errors, string field, string? label, bool bothEnds)
    {
        if (label is null)
            return;
        if (!bothEnds)
            errors[field] = ["End labels need both a min and a max."];
        else if (TextLength(label) > MaxLabelLength)
            errors[field] = [$"A label can be at most {MaxLabelLength} characters."];
    }

    private static Dictionary<string, string[]> Error(string field, string message) => new() { [field] = [message] };
}
