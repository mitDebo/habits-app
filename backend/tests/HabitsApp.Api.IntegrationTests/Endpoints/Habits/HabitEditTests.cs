using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Habits;

// Spec: v1-test-scenarios / slice 6 — editing habits.
// PUT /api/habits/{habitId} (root id) with the full new state, like POST: { "name", "kind", "settings" }.
// An edit updates the current version in place unless a result has been recorded since that version was created;
// then it makes a new version (same root id, parent = the old version, which is marked superseded).
// Answers 200 with the habit, shaped like GET /api/habits/{habitId}. "Today" is the profile's (America/New_York).
public class HabitEditTests(HabitsApiFactory factory) : ScheduleApiTest(factory)
{
    private sealed record HabitBody(
        Guid Id,
        string Kind,
        string Name,
        JsonElement Settings,
        List<Guid> Schedules
    );

    private sealed record VersionRow(
        Guid Id,
        Guid? ParentId,
        string Name,
        string Settings,
        bool Superseded
    );

    private const string Pages = """{"step":1,"min":0,"max":50,"unit":"pages"}""";
    private const string Lunch = """{"options":[{"emoji":"🥗","name":"Salad"},{"emoji":"🍔"},{"emoji":"🍕"}]}""";

    private static Task<HttpResponseMessage> PutHabit(HttpClient client, Guid habitId, string json) =>
        SendJson(client, HttpMethod.Put, $"/api/habits/{habitId}", json);

    private static string Habit(string name, string kind, string settings) =>
        $$"""{"name":"{{name}}","kind":"{{kind}}","settings":{{settings}}}""";

    private static async Task<HabitBody> Edited(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HabitBody>(Ct))!;
    }

    private static async Task<HabitBody> GetHabit(HttpClient client, Guid habitId)
    {
        var response = await client.GetAsync($"/api/habits/{habitId}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HabitBody>(Ct))!;
    }

    // Every version of a habit, oldest first, read straight from the table (versions aren't part of the API).
    private static async Task<List<VersionRow>> Versions(Guid habitId)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        return await db.Database.SqlQuery<VersionRow>($"""
            SELECT id AS "Id", parent_id AS "ParentId", name AS "Name", settings::text AS "Settings",
                   superseded_at IS NOT NULL AS "Superseded"
            FROM habits.habits WHERE root_id = {habitId}
            ORDER BY created_at, id
            """).ToListAsync(Ct);
    }

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expected).RootElement, actual),
            $"Expected {expected} but got {actual.GetRawText()}");

    private static void AssertJson(string expected, string actual) =>
        AssertJson(expected, JsonDocument.Parse(actual).RootElement);

    // ---- in place: nothing recorded yet ----------------------------------------------------------
    // With no results, nothing depends on the habit's old name or meaning: every edit updates its one row.

    [Fact]
    public async Task Renaming_a_habit_with_no_results_updates_it_in_place()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Raed");

        var habit = await Edited(await PutHabit(client, read, Habit("Read", "toggle", """{"mark":"✓"}""")));

        Assert.Equal((read, "Read"), (habit.Id, habit.Name));
        Assert.Equal("Read", (await GetHabit(client, read)).Name);
        var version = Assert.Single(await Versions(read));
        Assert.Equal((read, "Read", false), (version.Id, version.Name, version.Superseded));
    }

    // A change to what results would mean (range, unit) is in place too while nothing has been recorded.
    [Fact]
    public async Task Changing_a_numbers_range_and_unit_with_no_results_is_in_place()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var pages = await CreateHabit(client, "Pages", "number", Pages);

        var habit = await Edited(await PutHabit(client, pages,
            Habit("Pages", "number", """{"step":5,"min":0,"max":100,"unit":"minutes"}""")));

        AssertJson("""{"step":5,"min":0,"max":100,"unit":"minutes","displayType":"entry"}""", habit.Settings);
        var version = Assert.Single(await Versions(pages));
        AssertJson("""{"step":5,"min":0,"max":100,"unit":"minutes","displayType":"entry"}""", version.Settings);
    }

    // Removing, reordering and renaming options: still in place with nothing recorded.
    [Fact]
    public async Task Changing_a_choices_options_with_no_results_is_in_place()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var lunch = await CreateHabit(client, "Lunch", "choice", Lunch);

        var habit = await Edited(await PutHabit(client, lunch,
            Habit("Lunch", "choice", """{"options":[{"emoji":"🍕","name":"Pizza"},{"emoji":"🥗"}],"displayType":"wheel"}""")));

        AssertJson("""{"options":[{"emoji":"🍕","name":"Pizza"},{"emoji":"🥗"}],"displayType":"wheel"}""", habit.Settings);
        Assert.Single(await Versions(lunch));
    }

    [Fact]
    public async Task A_mixed_edit_with_no_results_is_one_in_place_update()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var pages = await CreateHabit(client, "Pages", "number", Pages);

        var habit = await Edited(await PutHabit(client, pages,
            Habit("Reading", "number", """{"step":1,"min":0,"max":30,"unit":"pages","displayType":"slider"}""")));

        Assert.Equal("Reading", habit.Name);
        var version = Assert.Single(await Versions(pages));
        Assert.Equal("Reading", version.Name);
        AssertJson("""{"step":1,"min":0,"max":30,"unit":"pages","displayType":"slider"}""", version.Settings);
    }

    // The same clean-up as creating: trimmed name, defaults filled in, blank optional text left out.
    [Fact]
    public async Task An_edit_is_cleaned_up_like_a_new_habit()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var pages = await CreateHabit(client, "Pages", "number", Pages);

        var habit = await Edited(await PutHabit(client, pages, Habit("  Reading  ", "number", """{"step":1,"unit":"  "}""")));

        Assert.Equal("Reading", habit.Name);
        AssertJson("""{"step":1,"displayType":"entry"}""", habit.Settings);
    }

    // Sending the habit exactly as it is (after clean-up) is fine and changes nothing.
    [Fact]
    public async Task An_edit_that_changes_nothing_is_200_and_writes_nothing()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var pages = await CreateHabit(client, "Pages", "number", Pages);
        var before = Assert.Single(await Versions(pages));

        var habit = await Edited(await PutHabit(client, pages, Habit(" Pages ", "number", Pages)));

        Assert.Equal("Pages", habit.Name);
        Assert.Equal(before, Assert.Single(await Versions(pages)));
    }

    [Fact]
    public async Task The_response_is_the_habit_with_its_schedules()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = await PutSchedules(client, Save(
            $$"""{"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[{"habitId":"{{read}}"}]}"""));
        var scheduleId = JsonDocument.Parse(await schedule.Content.ReadAsStringAsync(Ct)).RootElement[0].GetProperty("id").GetGuid();

        var habit = await Edited(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✗"}""")));

        Assert.Equal((read, "toggle", "Reading"), (habit.Id, habit.Kind, habit.Name));
        AssertJson("""{"mark":"✗"}""", habit.Settings);
        Assert.Equal([scheduleId], habit.Schedules);
    }

    // Editing a habit never writes to schedules: the schedule's revision stays, and it shows the edit.
    [Fact]
    public async Task Editing_a_habit_never_changes_its_schedules()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await PutSchedules(client, Save(
            $$"""{"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[{"habitId":"{{read}}"}]}"""));

        await Edited(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✓"}""")));

        var listed = await client.GetAsync("/api/schedules", Ct);
        var schedule = JsonDocument.Parse(await listed.Content.ReadAsStringAsync(Ct)).RootElement[0];
        Assert.Equal(1, schedule.GetProperty("revision").GetInt32());
        Assert.Equal("Reading", schedule.GetProperty("habits")[0].GetProperty("name").GetString());
    }
}
