using System.Globalization;

namespace HabitsApp.Api.Habits;

// What a habit may hold. Errors are keyed by the field's path in the API
// ("name", "settings.mark", "settings.options[1].emoji"), ready for a 400.
public static class HabitRules
{
    public const int MaxNameLength = 15;

    // Every kind, in the order the app offers them. Feeds the "kind" check constraint.
    public static IReadOnlyList<string> Kinds { get; } = ["toggle", "number", "choice"];

    // The marks a toggle may use: a check, or a cross ("crossed off", not "missed").
    public static IReadOnlyList<string> ToggleMarks { get; } = ["✓", "✗"];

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
        NumberSettings => throw new NotImplementedException(),
        ChoiceSettings => throw new NotImplementedException(),
        _ => throw new ArgumentOutOfRangeException(nameof(settings), settings.GetType().Name, "Unknown settings."),
    };

    private static IReadOnlyDictionary<string, string[]> ValidateToggle(ToggleSettings toggle) =>
        ToggleMarks.Contains(toggle.Mark)
            ? NoErrors
            : Error("settings.mark", "The mark must be ✓ or ✗.");

    private static Dictionary<string, string[]> Error(string field, string message) => new() { [field] = [message] };
}
