using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HabitsApp.Api.Habits;

// What a habit may hold. Errors are keyed by the field's path in the API
// ("name", "settings.mark", "settings.options[1].emoji"), ready for a 400.
public static class HabitRules
{
    public const int MaxNameLength = 15;
    public const int MaxUnitLength = 15;
    public const int MaxLabelLength = 15;
    public const int MaxStepDecimals = 10;
    public const int MinChoiceOptions = 2;
    public const int MaxOptionNameLength = 20;

    // Every kind, in the order the app offers them. Feeds the "kind" check constraint.
    public static IReadOnlyList<string> Kinds { get; } =
    [
        "toggle",
        "number",
        "choice",
    ];

    // The marks a toggle may use: a check, or a cross ("crossed off", not "missed").
    public static IReadOnlyList<string> ToggleMarks { get; } =
    [
        "✓",
        "✗",
    ];

    // How a number is recorded; the first is the default.
    public static IReadOnlyList<string> NumberDisplayTypes { get; } =
    [
        "entry",
        "dial",
        "slider",
    ];

    // How a choice is recorded; the first is the default.
    public static IReadOnlyList<string> ChoiceDisplayTypes { get; } =
    [
        "buttons",
        "dropdown",
        "wheel",
    ];

    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    // Length as a person counts it: one emoji (even 👨‍👩‍👧 or 👍🏽) is one character.
    // .NET's text elements are Unicode extended grapheme clusters, which group skin tones,
    // zero-width-joiner sequences, flags and combining accents into one character.
    public static int TextLength(string text) => new StringInfo(text).LengthInTextElements;

    // True for exactly one emoji (with any skin tone, joiners, flags or keycaps), nothing else.
    // One grapheme cluster, and that cluster has to look like an emoji (see IsEmojiCluster).
    public static bool IsSingleEmoji(string? text) =>
        !string.IsNullOrEmpty(text) && TextLength(text) == 1 && IsEmojiCluster(text);

    private const int Vs16 = 0xFE0F;          // "show as emoji" selector, as in ❤️
    private const int KeycapMark = 0x20E3;    // combining keycap, as in 1️⃣

    // .NET has no "is emoji" check, so this follows Unicode's emoji rules closely enough for
    // what people pick from an emoji keyboard:
    // - a flag is exactly two regional indicators (🇺🇸);
    // - a keycap is 0-9, # or *, an optional VS16, then the keycap mark (1️⃣);
    // - anything with VS16 asks to be shown as an emoji (❤️), so it counts if it starts with a symbol;
    // - anything starting in the main emoji planes (U+1F000–U+1FAFF) counts, skin tones and
    //   zero-width-joiner sequences included (👍🏽, 👨‍👩‍👧), except a bare skin-tone swatch;
    // - the few older symbols that show as emoji by default (✅, ⭐, ⚽…) count.
    // Plain text symbols such as ✓ or ★ without VS16 don't.
    private static bool IsEmojiCluster(string cluster)
    {
        var runes = cluster.EnumerateRunes().Select(r => r.Value).ToList();
        var first = runes[0];

        if (IsRegionalIndicator(first))
            return runes.Count == 2 && IsRegionalIndicator(runes[1]);

        if (first is >= 0x30 and <= 0x39 or 0x23 or 0x2A) // 0-9, # or *
            return runes[^1] == KeycapMark && (runes.Count == 2 || (runes.Count == 3 && runes[1] == Vs16));

        if (runes.Contains(Vs16))
            return !Rune.IsLetterOrDigit(new Rune(first)) && !Rune.IsWhiteSpace(new Rune(first));

        if (first is >= 0x1F3FB and <= 0x1F3FF)
            return false;

        return first is >= 0x1F000 and <= 0x1FAFF || DefaultEmojiSymbols.Contains(first);
    }

    private static bool IsRegionalIndicator(int codePoint) => codePoint is >= 0x1F1E6 and <= 0x1F1FF;

    // Symbols below U+1F000 that Unicode shows as emoji by default (Emoji_Presentation=Yes).
    private static readonly HashSet<int> DefaultEmojiSymbols =
    [
        0x231A, 0x231B, 0x23E9, 0x23EA, 0x23EB, 0x23EC, 0x23F0, 0x23F3, 0x25FD, 0x25FE,
        0x2614, 0x2615, 0x2648, 0x2649, 0x264A, 0x264B, 0x264C, 0x264D, 0x264E, 0x264F,
        0x2650, 0x2651, 0x2652, 0x2653, 0x267F, 0x2693, 0x26A1, 0x26AA, 0x26AB, 0x26BD,
        0x26BE, 0x26C4, 0x26C5, 0x26CE, 0x26D4, 0x26EA, 0x26F2, 0x26F3, 0x26F5, 0x26FA,
        0x26FD, 0x2705, 0x270A, 0x270B, 0x2728, 0x274C, 0x274E, 0x2753, 0x2754, 0x2755,
        0x2757, 0x2795, 0x2796, 0x2797, 0x27B0, 0x27BF, 0x2B1B, 0x2B1C, 0x2B50, 0x2B55,
    ];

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
        ChoiceSettings choice => ValidateChoice(choice),
        _ => throw new UnreachableException($"No rules for {settings.GetType().Name}."),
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

        if (!NumberDisplayTypes.Contains(number.DisplayType))
            errors["settings.show"] = ["Show must be entry, dial or slider."];
        else if (number.DisplayType == "slider" && !bothEnds)
            errors["settings.show"] = ["A slider needs both a min and a max."];

        return errors;
    }

    private static IReadOnlyDictionary<string, string[]> ValidateChoice(ChoiceSettings choice)
    {
        var errors = new Dictionary<string, string[]>();

        if (choice.Options.Count < MinChoiceOptions)
            errors["settings.options"] = [$"A choice needs at least {MinChoiceOptions} options."];

        var seen = new HashSet<string>();
        for (var i = 0; i < choice.Options.Count; i++)
        {
            var option = choice.Options[i];
            if (!IsSingleEmoji(option.Emoji))
                errors[$"settings.options[{i}].emoji"] = ["Each option needs exactly one emoji."];
            else if (!seen.Add(option.Emoji))
                errors[$"settings.options[{i}].emoji"] = ["No two options can use the same emoji."];

            if (option.Name is { } name && TextLength(name) > MaxOptionNameLength)
                errors[$"settings.options[{i}].name"] = [$"An option name can be at most {MaxOptionNameLength} characters."];
        }

        if (!ChoiceDisplayTypes.Contains(choice.DisplayType))
            errors["settings.show"] = ["Show must be buttons, dropdown or wheel."];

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
