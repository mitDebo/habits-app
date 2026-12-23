using HabitsApp.Api.Habits;

namespace HabitsApp.Api.UnitTests.Habits;

public class HabitRulesTests
{
    private static void AssertValid(IReadOnlyDictionary<string, string[]> errors) =>
        Assert.True(errors.Count == 0, "Unexpected errors: " + string.Join(", ", errors.Keys));

    private static void AssertInvalid(IReadOnlyDictionary<string, string[]> errors, string field) =>
        Assert.Contains(field, errors.Keys);

    // ---- kinds ----

    [Fact]
    public void Kinds_are_toggle_number_and_choice()
    {
        Assert.Equal(["toggle", "number", "choice"], HabitRules.Kinds);
    }

    // ---- counting characters the way a person does ----

    [Theory]
    [InlineData("Read", 4)]
    [InlineData("Read 📚", 6)]
    [InlineData("👍🏽", 1)]      // thumbs up + skin tone
    [InlineData("👨‍👩‍👧", 1)]    // three people joined by zero-width joiners
    [InlineData("🇺🇸", 1)]      // a flag: two regional indicators
    [InlineData("cafe\u0301", 4)] // é written as e + combining accent
    public void Text_length_counts_what_a_person_sees(string text, int expected)
    {
        Assert.Equal(expected, HabitRules.TextLength(text));
    }

    // ---- name ----

    [Theory]
    [InlineData("Read")]
    [InlineData("Fifteen chars!!")]       // exactly 15
    [InlineData("📚📚📚📚📚📚📚📚📚📚📚📚📚📚📚")] // 15 emoji
    public void Names_up_to_15_characters_are_valid(string name)
    {
        AssertValid(HabitRules.ValidateName(name));
    }

    [Theory]
    [InlineData("Sixteen chars!!!")]
    [InlineData("")]
    [InlineData(null)]
    public void Empty_or_long_names_are_invalid(string? name)
    {
        AssertInvalid(HabitRules.ValidateName(name), "name");
    }

    // ---- toggle ----

    [Theory]
    [InlineData("✓")]
    [InlineData("✗")]
    public void Toggle_marks_are_check_or_cross(string mark)
    {
        AssertValid(HabitRules.ValidateSettings(new ToggleSettings(mark)));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("✔")] // a different check character
    [InlineData("")]
    public void Any_other_toggle_mark_is_invalid(string mark)
    {
        AssertInvalid(HabitRules.ValidateSettings(new ToggleSettings(mark)), "settings.mark");
    }
}
