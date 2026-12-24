using HabitsApp.Api.Schedules;

namespace HabitsApp.Api.UnitTests.Schedules;

public class ScheduleRulesTests
{
    private static void AssertValid(IReadOnlyDictionary<string, string[]> errors) =>
        Assert.True(errors.Count == 0, "Unexpected errors: " + string.Join(", ", errors.Keys));

    private static void AssertInvalid(IReadOnlyDictionary<string, string[]> errors, string field) =>
        Assert.Contains(field, errors.Keys);

    // ---- name ----

    [Theory]
    [InlineData("Schedule 1")]
    [InlineData("Twenty characters!!!")]                    // exactly 20
    [InlineData("📅📅📅📅📅📅📅📅📅📅📅📅📅📅📅📅📅📅📅📅")]   // 20 emoji
    public void Names_up_to_20_characters_are_valid(string name)
    {
        AssertValid(ScheduleRules.ValidateName(name));
    }

    [Theory]
    [InlineData("Twenty-one characters")]
    [InlineData("")]
    [InlineData(null)]
    public void Empty_or_long_names_are_invalid(string? name)
    {
        AssertInvalid(ScheduleRules.ValidateName(name), "name");
    }

    // ---- cycle length ----

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(366)]
    public void Cycles_of_1_to_366_days_are_valid(int cycleLength)
    {
        AssertValid(ScheduleRules.ValidateCycleLength(cycleLength));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(367)]
    public void Any_other_cycle_length_is_invalid(int cycleLength)
    {
        AssertInvalid(ScheduleRules.ValidateCycleLength(cycleLength), "cycleLength");
    }

    // ---- number of schedules ----

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void Up_to_5_active_schedules_are_allowed(int activeSchedules)
    {
        AssertValid(ScheduleRules.ValidateScheduleCount(activeSchedules));
    }

    [Fact]
    public void A_sixth_active_schedule_is_not()
    {
        AssertInvalid(ScheduleRules.ValidateScheduleCount(6), "schedules");
    }
}
