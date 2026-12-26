using HabitsApp.Api.Habits;
using HabitsApp.Api.Recording;

namespace HabitsApp.Api.UnitTests.Recording;

// A recorded value, checked against the habit's current settings. Values arrive already read for the habit's kind
// (shape, types and unknown fields are the service's job); these are the rules on what they hold.
// Errors are keyed by the value's field: "toggled", "number" or "emoji".
public class ResultRulesTests
{
    private static void AssertValid(IReadOnlyDictionary<string, string[]> errors) =>
        Assert.True(errors.Count == 0, "Unexpected errors: " + string.Join(", ", errors.Keys));

    private static void AssertInvalid(IReadOnlyDictionary<string, string[]> errors, string field) =>
        Assert.Contains(field, errors.Keys);

    // ---- toggle ----

    [Fact]
    public void A_toggle_is_recorded_as_toggled()
    {
        AssertValid(ResultRules.Validate(new ToggleSettings(), new ToggleValue(true)));
    }

    // An empty day already means "not toggled"; clearing a day is DELETE.
    [Fact]
    public void A_toggle_cant_be_recorded_as_not_toggled()
    {
        AssertInvalid(ResultRules.Validate(new ToggleSettings(), new ToggleValue(false)), "toggled");
    }

    // ---- number ----
    // Inside min and max (both included, each optional), and on a step: steps count from min, or from 0 without one.

    private static readonly NumberSettings Pages = new(Step: 0.5m, Min: 0m, Max: 10m);

    public static TheoryData<NumberSettings, decimal> ValidNumbers => new()
    {
        { Pages, 0m },                                         // min itself
        { Pages, 10m },                                        // max itself
        { Pages, 7.5m },
        { new(Step: 1m), -3m },                                // no min or max: any whole number
        { new(Step: 0.25m), -0.75m },                          // no min: steps from 0, negatives too
        { new(Step: 2m, Min: 1m), 3m },                        // steps from min: 1, 3, 5…
        { new(Step: 2m, Min: 1m, Max: 9m), 9m },
        { new(Step: 0.1m), 0.3m },                             // decimals are exact (no floating-point drift)
        { new(Step: 1m, Max: 5m), -100m },                     // only a max
    };

    [Theory]
    [MemberData(nameof(ValidNumbers))]
    public void Numbers_inside_the_range_and_on_a_step_are_valid(NumberSettings settings, decimal number)
    {
        AssertValid(ResultRules.Validate(settings, new NumberValue(number)));
    }

    public static TheoryData<NumberSettings, decimal> InvalidNumbers => new()
    {
        { Pages, -0.5m },                                      // below min
        { Pages, 10.5m },                                      // above max
        { Pages, 7.25m },                                      // between steps
        { new(Step: 2m, Min: 1m), 4m },                        // steps count from min (1, 3, 5…), not from 0
        { new(Step: 3m, Min: 0m, Max: 10m), 10m },             // max itself, but not on a step (0, 3, 6, 9)
        { new(Step: 0.1m), 0.35m },
        { new(Step: 1m, Min: 5m), 4m },                        // only a min
    };

    [Theory]
    [MemberData(nameof(InvalidNumbers))]
    public void Numbers_outside_the_range_or_between_steps_are_invalid(NumberSettings settings, decimal number)
    {
        AssertInvalid(ResultRules.Validate(settings, new NumberValue(number)), "number");
    }

    // ---- choice ----
    // One of the habit's options, exactly as the option's emoji is written.

    private static readonly ChoiceSettings Lunch = new([new("🥗", "Salad"), new("🍔")]);

    [Theory]
    [InlineData("🥗")]
    [InlineData("🍔")]
    public void An_option_is_a_valid_choice(string emoji)
    {
        AssertValid(ResultRules.Validate(Lunch, new ChoiceValue(emoji)));
    }

    [Theory]
    [InlineData("🍕")]          // not an option
    [InlineData("")]
    [InlineData("🥗🍔")]        // two options together aren't one
    [InlineData("Salad")]       // the option's name isn't its emoji
    public void Anything_else_is_an_invalid_choice(string emoji)
    {
        AssertInvalid(ResultRules.Validate(Lunch, new ChoiceValue(emoji)), "emoji");
    }
}
