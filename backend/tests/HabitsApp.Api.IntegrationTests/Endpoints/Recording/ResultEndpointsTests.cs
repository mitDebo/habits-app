using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Recording;

// Spec: v1-test-scenarios / slice 5 — recording.
// PUT /api/results/{habitId}/{date} with the value: toggle { "toggled": true }, number { "number": 7.5 },
// choice { "emoji": "🥗" }; answers 200 with { "habitId", "date", "value" }.
// DELETE /api/results/{habitId}/{date} clears a day. GET /api/results?from=&to= lists the caller's results.
// "Today" is the profile's (America/New_York). Most tests record on Wed 18 Nov 2026, in a weekly schedule from Mon 16.
public class ResultEndpointsTests(HabitsApiFactory factory) : ScheduleApiTest(factory)
{
    private sealed record ResultBody(
        Guid HabitId,
        DateOnly Date,
        JsonElement Value
    );

    private static readonly DateOnly Wed18 = new(2026, 11, 18);

    private const string Pages = """{"step":0.5,"min":0,"max":10}""";
    private const string Lunch = """{"options":[{"emoji":"🥗"},{"emoji":"🍔"}]}""";

    // A schedule holding the given habits (no removed days).
    private static string ScheduleWith(string name, string start, int cycleLength, params Guid[] habits) =>
        $$"""{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}},"habits":[{{string.Join(",", habits.Select(h => $$"""{"habitId":"{{h}}"}"""))}}]}""";

    // Today Wed 18 Nov; one weekly schedule from Mon 16 holding the given habits.
    private async Task<HttpClient> UserWithWeeklySchedule(Func<HttpClient, Task<Guid[]>> habits)
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var ids = await habits(client);
        var response = await PutSchedules(client, Save(ScheduleWith("Weekly", "2026-11-16", 7, ids)));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static Task<HttpResponseMessage> PutResult(HttpClient client, Guid habitId, DateOnly date, string value) =>
        SendJson(client, HttpMethod.Put, $"/api/results/{habitId}/{date:yyyy-MM-dd}", value);

    private static async Task<ResultBody> Recorded(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ResultBody>(Ct))!;
    }

    private static async Task<List<ResultBody>> GetResults(HttpClient client, string from, string to)
    {
        var response = await client.GetAsync($"/api/results?from={from}&to={to}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ResultBody>>(Ct))!;
    }

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expected).RootElement, actual),
            $"Expected {expected} but got {actual.GetRawText()}");

    // ---- recording and reading back ------------------------------------------------------------

    [Fact]
    public async Task A_toggle_can_be_recorded_and_read_back()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);

        var result = await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));

        Assert.Equal((read, Wed18), (result.HabitId, result.Date));
        AssertJson("""{"toggled":true}""", result.Value);
        var listed = Assert.Single(await GetResults(client, "2026-11-16", "2026-11-22"));
        Assert.Equal((read, Wed18), (listed.HabitId, listed.Date));
        AssertJson("""{"toggled":true}""", listed.Value);
    }

    // A crossed-off toggle (mark ✗) records the same way: "toggled" is about the tap, not about being done.
    [Fact]
    public async Task A_crossed_off_toggle_records_the_same_way()
    {
        Guid junk = default;
        var client = await UserWithWeeklySchedule(async c =>
            [junk = await CreateHabit(c, "Junk food", "toggle", """{"mark":"✗"}""")]);

        var result = await Recorded(await PutResult(client, junk, Wed18, """{"toggled":true}"""));

        AssertJson("""{"toggled":true}""", result.Value);
    }

    [Fact]
    public async Task A_number_can_be_recorded_and_read_back()
    {
        Guid pages = default;
        var client = await UserWithWeeklySchedule(async c => [pages = await CreateHabit(c, "Pages", "number", Pages)]);

        var result = await Recorded(await PutResult(client, pages, Wed18, """{"number":7.5}"""));

        AssertJson("""{"number":7.5}""", result.Value);
        AssertJson("""{"number":7.5}""", Assert.Single(await GetResults(client, "2026-11-18", "2026-11-18")).Value);
    }

    [Fact]
    public async Task A_choice_can_be_recorded_and_read_back()
    {
        Guid lunch = default;
        var client = await UserWithWeeklySchedule(async c => [lunch = await CreateHabit(c, "Lunch", "choice", Lunch)]);

        var result = await Recorded(await PutResult(client, lunch, Wed18, """{"emoji":"🍔"}"""));

        AssertJson("""{"emoji":"🍔"}""", result.Value);
        AssertJson("""{"emoji":"🍔"}""", Assert.Single(await GetResults(client, "2026-11-18", "2026-11-18")).Value);
    }

    private sealed record ResultRow(
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt
    );

    // Recording a day again replaces its value: still one row, and updated_at moves.
    [Fact]
    public async Task Recording_a_day_again_replaces_its_value()
    {
        Guid pages = default;
        var client = await UserWithWeeklySchedule(async c => [pages = await CreateHabit(c, "Pages", "number", Pages)]);
        await Recorded(await PutResult(client, pages, Wed18, """{"number":7.5}"""));
        Factory.Clock.Advance(TimeSpan.FromMinutes(5));

        var result = await Recorded(await PutResult(client, pages, Wed18, """{"number":8}"""));

        AssertJson("""{"number":8}""", result.Value);
        AssertJson("""{"number":8}""", Assert.Single(await GetResults(client, "2026-11-18", "2026-11-18")).Value);
        await using var db = DatabaseFixture.CreateDbContext();
        var row = Assert.Single(await db.Database.SqlQuery<ResultRow>($"""
            SELECT created_at AS "CreatedAt", updated_at AS "UpdatedAt" FROM habits.results
            WHERE root_habit_id = {pages} AND date = {Wed18}
            """).ToListAsync(Ct));
        Assert.True(row.UpdatedAt > row.CreatedAt, $"updated_at {row.UpdatedAt} should be after created_at {row.CreatedAt}");
    }

    // Each habit and day has its own result. (Compared without order: GET's order isn't part of the contract.)
    [Fact]
    public async Task Each_habit_and_day_has_its_own_result()
    {
        Guid read = default, run = default;
        var client = await UserWithWeeklySchedule(async c =>
            [read = await CreateHabit(c, "Read"), run = await CreateHabit(c, "Run")]);
        var monday = new DateOnly(2026, 11, 16);

        await Recorded(await PutResult(client, read, monday, """{"toggled":true}"""));
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));
        await Recorded(await PutResult(client, run, Wed18, """{"toggled":true}"""));

        var results = await GetResults(client, "2026-11-16", "2026-11-22");
        Assert.Equal(
            new[] { (read, monday), (read, Wed18), (run, Wed18) }.Order(),
            results.Select(r => (r.HabitId, r.Date)).Order());
    }

    // Results belong to the habit, not to a schedule: in two schedules, one result shows once, for both.
    [Fact]
    public async Task A_result_belongs_to_the_habit_not_to_a_schedule()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            ScheduleWith("Mornings", "2026-11-16", 7, read),
            ScheduleWith("Evenings", "2026-11-16", 7, read)))).StatusCode);

        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));

        Assert.Single(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    [Fact]
    public async Task Put_without_a_token_is_401()
    {
        Guid read = default;
        await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);

        var response = await PutResult(Factory.CreateClient(), read, Wed18, """{"toggled":true}""");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Get_without_a_token_is_401()
    {
        var response = await Factory.CreateClient().GetAsync("/api/results?from=2026-11-16&to=2026-11-22", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- value validation ----------------------------------------------------------------------
    // A sample of each mistake; ResultRulesTests covers every rule. Checked against the habit's current settings.
    // Pages: step 0.5 from 0, up to 10. Lunch: 🥗 or 🍔.

    [Theory]
    [InlineData("toggle", null, """{"toggled":false}""", "toggled")]       // only true: an empty day is "not toggled"
    [InlineData("toggle", null, """{"toggled":"yes"}""", "toggled")]
    [InlineData("toggle", null, """{}""", "toggled")]
    [InlineData("number", Pages, """{"number":10.5}""", "number")]        // above max
    [InlineData("number", Pages, """{"number":-0.5}""", "number")]        // below min
    [InlineData("number", Pages, """{"number":7.25}""", "number")]        // not on a step
    [InlineData("number", Pages, """{"number":"7"}""", "number")]         // text, not a number
    [InlineData("number", Pages, """{}""", "number")]
    [InlineData("choice", Lunch, """{"emoji":"🍕"}""", "emoji")]          // not one of the options
    [InlineData("choice", Lunch, """{"emoji":null}""", "emoji")]
    public async Task An_invalid_value_is_400_naming_the_field_and_saves_nothing(
        string kind, string? settings, string value, string field)
    {
        Guid habit = default;
        var client = await UserWithWeeklySchedule(async c => [habit = await CreateHabit(c, "Habit", kind, settings)]);

        var response = await PutResult(client, habit, Wed18, value);

        await AssertValidationError(response, field);
        Assert.Empty(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    // A value shaped for another kind: its field is one this habit's values don't have.
    [Theory]
    [InlineData("toggle", null, """{"number":1}""", "number")]
    [InlineData("number", Pages, """{"emoji":"🥗"}""", "emoji")]
    [InlineData("choice", Lunch, """{"toggled":true}""", "toggled")]
    [InlineData("number", Pages, """{"number":1,"note":"tired"}""", "note")]
    public async Task A_value_for_another_kind_is_400_naming_the_unknown_field(
        string kind, string? settings, string value, string field)
    {
        Guid habit = default;
        var client = await UserWithWeeklySchedule(async c => [habit = await CreateHabit(c, "Habit", kind, settings)]);

        var response = await PutResult(client, habit, Wed18, value);

        await AssertUnknownField(response, field);
        Assert.Empty(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    // With no min, steps count from 0, so a negative on-step value is fine.
    [Fact]
    public async Task A_number_without_a_min_takes_any_value_on_a_step()
    {
        Guid weight = default;
        var client = await UserWithWeeklySchedule(async c =>
            [weight = await CreateHabit(c, "Weight change", "number", """{"step":0.5}""")]);

        var result = await Recorded(await PutResult(client, weight, Wed18, """{"number":-1.5}"""));

        AssertJson("""{"number":-1.5}""", result.Value);
    }

    // ---- which days are recordable -------------------------------------------------------------
    // Not in the future (profile's time zone), and in the shown current cycle of an active schedule holding the habit,
    // not a removed day there. Otherwise 400 on "date", nothing saved: finished cycles are closed.

    private static DateOnly Nov(int day) => new(2026, 11, day);

    private static async Task AssertNotRecordable(HttpClient client, Guid habit, DateOnly date)
    {
        var response = await PutResult(client, habit, date, """{"toggled":true}""");
        await AssertValidationError(response, "date");
        Assert.Empty(await GetResults(client, "2026-11-01", "2026-11-30"));
    }

    // Weekly from Mon 16, today Wed 18: the cycle's first day up to today.
    [Theory]
    [InlineData(16)]
    [InlineData(17)]
    [InlineData(18)]
    public async Task Days_of_the_current_cycle_up_to_today_are_recordable(int day)
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);

        var result = await Recorded(await PutResult(client, read, Nov(day), """{"toggled":true}"""));

        Assert.Equal(Nov(day), result.Date);
    }

    [Fact]
    public async Task A_day_after_today_is_400()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);

        await AssertNotRecordable(client, read, Nov(19));
    }

    // 03:00 UTC on Thu 19 is still 22:00 Wed 18 in New York: Thu 19 is tomorrow for this user.
    [Fact]
    public async Task Today_is_the_profiles_today()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);
        Factory.Clock.Set(new DateTimeOffset(2026, 11, 19, 3, 0, 0, TimeSpan.Zero));

        await AssertNotRecordable(client, read, Nov(19));
    }

    // Weekly from Mon 9: the previous cycle (Mon 9 – Sun 15) is finished, so it's closed.
    [Fact]
    public async Task A_day_of_the_previous_cycle_is_400()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(ScheduleWith("Weekly", "2026-11-09", 7, read)))).StatusCode);

        await AssertNotRecordable(client, read, Nov(15));
    }

    // Tuesday (position 1) is removed for this habit: nothing is expected that day.
    [Fact]
    public async Task A_removed_day_is_400()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            $$"""{"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[{"habitId":"{{read}}","removedDays":[1]}]}"""))).StatusCode);

        await AssertNotRecordable(client, read, Nov(17));
        await Recorded(await PutResult(client, read, Nov(16), """{"toggled":true}"""));
    }

    [Fact]
    public async Task A_habit_in_no_schedule_is_400()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");

        await AssertNotRecordable(client, read, Nov(18));
    }

    [Fact]
    public async Task A_habit_only_in_a_deleted_schedule_is_400()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var saved = await PutSchedules(client, Save(ScheduleWith("Weekly", "2026-11-16", 7, read)));
        var schedule = JsonDocument.Parse(await saved.Content.ReadAsStringAsync(Ct)).RootElement[0];
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            $$"""{"id":"{{schedule.GetProperty("id").GetGuid()}}","revision":{{schedule.GetProperty("revision").GetInt32()}},"deleted":true}"""))).StatusCode);

        await AssertNotRecordable(client, read, Nov(18));
    }

    // One schedule allowing the day is enough. Mon 16 is in "Weekly"'s current cycle (Mon 16 – Sun 22) but only in
    // "Three days"'s previous one (Sat 14 – Mon 16; its current is Tue 17 – Thu 19). Sun 15 is open in neither.
    [Fact]
    public async Task A_day_open_in_any_of_the_habits_schedules_is_recordable()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            ScheduleWith("Weekly", "2026-11-09", 7, read),
            ScheduleWith("Three days", "2026-11-14", 3, read)))).StatusCode);

        await Recorded(await PutResult(client, read, Nov(16), """{"toggled":true}"""));
        var closed = await PutResult(client, read, Nov(15), """{"toggled":true}""");
        await AssertValidationError(closed, "date");
    }

    // Start moved past today (Mon 16 → Thu 19): the leftover days Mon 16 – Wed 18 are closed, today included
    // (decided Dec 25), and Thu 19 is still in the future.
    [Fact]
    public async Task While_the_upcoming_version_is_shown_the_leftover_days_are_closed()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var saved = await PutSchedules(client, Save(ScheduleWith("Weekly", "2026-11-02", 7, read)));
        var schedule = JsonDocument.Parse(await saved.Content.ReadAsStringAsync(Ct)).RootElement[0];
        Today(2026, 11, 18);
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            $$"""{"id":"{{schedule.GetProperty("id").GetGuid()}}","revision":{{schedule.GetProperty("revision").GetInt32()}},"name":"Weekly","start":"2026-11-19","cycleLength":7}"""))).StatusCode);

        await AssertNotRecordable(client, read, Nov(18));
    }

    // Removed from its only schedule this cycle: its days close (its results stay; see "carried over").
    [Fact]
    public async Task A_habit_removed_from_its_schedule_is_400()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var saved = await PutSchedules(client, Save(ScheduleWith("Weekly", "2026-11-16", 7, read)));
        var schedule = JsonDocument.Parse(await saved.Content.ReadAsStringAsync(Ct)).RootElement[0];
        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            $$"""{"id":"{{schedule.GetProperty("id").GetGuid()}}","revision":{{schedule.GetProperty("revision").GetInt32()}},"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[]}"""))).StatusCode);

        await AssertNotRecordable(client, read, Nov(18));
    }

    // ---- habits that aren't yours ---------------------------------------------------------------
    // 404, never 403: another user's habit, a deleted one and a missing one all look the same.

    [Theory]
    [InlineData("someone else's")]
    [InlineData("deleted")]
    [InlineData("missing")]
    public async Task A_habit_that_isnt_yours_is_404(string which)
    {
        Guid mine = default;
        var client = await UserWithWeeklySchedule(async c => [mine = await CreateHabit(c, "Read")]);
        var habit = which switch
        {
            "someone else's" => await CreateHabit(await NewUser(), "Theirs"),
            "deleted" => mine,
            _ => Guid.NewGuid(),
        };
        if (which == "deleted")
        {
            await using var db = DatabaseFixture.CreateDbContext();
            await db.Database.ExecuteSqlAsync($"UPDATE habits.habits SET deleted_at = now() WHERE root_id = {mine}", Ct);
        }

        var response = await PutResult(client, habit, Wed18, """{"toggled":true}""");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- clearing a day -------------------------------------------------------------------------
    // DELETE soft-deletes the day's result (204); recording the day again revives the row. Same day rules as recording.

    private static Task<HttpResponseMessage> DeleteResult(HttpClient client, Guid habitId, DateOnly date) =>
        client.DeleteAsync($"/api/results/{habitId}/{date:yyyy-MM-dd}", Ct);

    private sealed record StoredResult(
        string Value,
        bool Cleared
    );

    // Every row for the habit and day, cleared ones included, read straight from the table.
    private static async Task<List<StoredResult>> StoredResults(Guid habitId, DateOnly date)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        return await db.Database.SqlQuery<StoredResult>($"""
            SELECT value::text AS "Value", deleted_at IS NOT NULL AS "Cleared" FROM habits.results
            WHERE root_habit_id = {habitId} AND date = {date}
            """).ToListAsync(Ct);
    }

    [Fact]
    public async Task Clearing_a_day_removes_its_result()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));

        var response = await DeleteResult(client, read, Wed18);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    // Soft: the row stays, marked cleared.
    [Fact]
    public async Task Clearing_a_day_keeps_its_row()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));

        await DeleteResult(client, read, Wed18);

        Assert.True(Assert.Single(await StoredResults(read, Wed18)).Cleared);
    }

    [Fact]
    public async Task Recording_a_cleared_day_again_revives_its_row()
    {
        Guid pages = default;
        var client = await UserWithWeeklySchedule(async c => [pages = await CreateHabit(c, "Pages", "number", Pages)]);
        await Recorded(await PutResult(client, pages, Wed18, """{"number":7.5}"""));
        await DeleteResult(client, pages, Wed18);

        var result = await Recorded(await PutResult(client, pages, Wed18, """{"number":3}"""));

        AssertJson("""{"number":3}""", result.Value);
        var row = Assert.Single(await StoredResults(pages, Wed18));
        Assert.False(row.Cleared);
        AssertJson("""{"number":3}""", JsonDocument.Parse(row.Value).RootElement);
    }

    [Fact]
    public async Task Clearing_an_empty_day_is_204_and_changes_nothing()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);

        var response = await DeleteResult(client, read, Wed18);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await StoredResults(read, Wed18));
    }

    // Recorded on Wed 18 while its cycle was open; on Mon 23 that cycle is finished, so the day can't be cleared.
    [Fact]
    public async Task Clearing_a_day_of_a_finished_cycle_is_400_and_keeps_its_result()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));
        Today(2026, 11, 23);

        var response = await DeleteResult(client, read, Wed18);

        await AssertValidationError(response, "date");
        Assert.Single(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    [Fact]
    public async Task Clearing_someone_elses_habit_is_404()
    {
        Guid theirs = default;
        var owner = await UserWithWeeklySchedule(async c => [theirs = await CreateHabit(c, "Theirs")]);
        await Recorded(await PutResult(owner, theirs, Wed18, """{"toggled":true}"""));
        var other = await NewUser();

        var response = await DeleteResult(other, theirs, Wed18);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Single(await GetResults(owner, "2026-11-16", "2026-11-22"));
    }

    [Fact]
    public async Task Delete_without_a_token_is_401()
    {
        Guid read = default;
        await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);

        var response = await DeleteResult(Factory.CreateClient(), read, Wed18);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- GET: the range, whose results, and what's carried over ---------------------------------
    // from and to are both included; at most 400 days in all.

    [Theory]
    [InlineData("?to=2026-11-22", "from")]                       // from missing
    [InlineData("?from=2026-11-16", "to")]                       // to missing
    [InlineData("?from=2026-11-22&to=2026-11-16", "to")]         // to before from
    [InlineData("?from=2026-01-01&to=2027-02-05", "to")]         // 401 days
    public async Task A_bad_range_is_400_naming_the_field(string query, string field)
    {
        var client = await NewUser();

        var response = await client.GetAsync($"/api/results{query}", Ct);

        await AssertValidationError(response, field);
    }

    [Fact]
    public async Task A_range_of_400_days_is_fine()
    {
        var client = await NewUser();

        Assert.Empty(await GetResults(client, "2026-01-01", "2027-02-04"));
    }

    // A date that isn't a date never reaches our rules: the framework refuses it (a plain 400).
    [Fact]
    public async Task A_date_that_isnt_a_date_is_400()
    {
        var client = await NewUser();

        var response = await client.GetAsync("/api/results?from=2026-13-01&to=2026-11-22", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Only_results_inside_the_range_come_back()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);
        await Recorded(await PutResult(client, read, Nov(16), """{"toggled":true}"""));
        await Recorded(await PutResult(client, read, Nov(17), """{"toggled":true}"""));
        await Recorded(await PutResult(client, read, Nov(18), """{"toggled":true}"""));

        var results = await GetResults(client, "2026-11-17", "2026-11-18");

        Assert.Equal(new[] { Nov(17), Nov(18) }, results.Select(r => r.Date).Order());
    }

    [Fact]
    public async Task Other_users_results_never_appear()
    {
        Guid alices = default, bobs = default;
        var alice = await UserWithWeeklySchedule(async c => [alices = await CreateHabit(c, "Alice's")]);
        var bob = await UserWithWeeklySchedule(async c => [bobs = await CreateHabit(c, "Bob's")]);
        await Recorded(await PutResult(alice, alices, Wed18, """{"toggled":true}"""));
        await Recorded(await PutResult(bob, bobs, Wed18, """{"toggled":true}"""));

        Assert.Equal([alices], (await GetResults(alice, "2026-11-16", "2026-11-22")).Select(r => r.HabitId));
        Assert.Equal([bobs], (await GetResults(bob, "2026-11-16", "2026-11-22")).Select(r => r.HabitId));
    }

    [Fact]
    public async Task A_user_without_a_profile_has_no_results()
    {
        var client = UserWithoutProfile();

        Assert.Empty(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    // Results belong to the habit, so removing it from its schedule hides nothing from GET, and adding it back
    // finds them all still there.
    [Fact]
    public async Task A_habits_results_survive_removing_it_from_a_schedule_and_adding_it_back()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var saved = await PutSchedules(client, Save(ScheduleWith("Weekly", "2026-11-16", 7, read)));
        var id = JsonDocument.Parse(await saved.Content.ReadAsStringAsync(Ct)).RootElement[0].GetProperty("id").GetGuid();
        await Recorded(await PutResult(client, read, Nov(16), """{"toggled":true}"""));
        await Recorded(await PutResult(client, read, Nov(17), """{"toggled":true}"""));

        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            $$"""{"id":"{{id}}","revision":1,"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[]}"""))).StatusCode);
        Assert.Equal(2, (await GetResults(client, "2026-11-16", "2026-11-22")).Count);

        Assert.Equal(HttpStatusCode.OK, (await PutSchedules(client, Save(
            $$"""{"id":"{{id}}","revision":2,"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[{"habitId":"{{read}}"}]}"""))).StatusCode);
        Assert.Equal(new[] { Nov(16), Nov(17) }, (await GetResults(client, "2026-11-16", "2026-11-22")).Select(r => r.Date).Order());
    }

    // Recorded while its cycle was open; once the cycle is over, the result still comes back (for the greyed,
    // read-only days of the previous cycle), but recording over it is refused.
    [Fact]
    public async Task The_previous_cycles_results_come_back_but_are_closed()
    {
        Guid read = default;
        var client = await UserWithWeeklySchedule(async c => [read = await CreateHabit(c, "Read")]);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));
        Today(2026, 11, 23);

        Assert.Single(await GetResults(client, "2026-11-16", "2026-11-22"));
        await AssertValidationError(await PutResult(client, read, Wed18, """{"toggled":true}"""), "date");
    }
}
