using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static HabitsApp.Api.IntegrationTests.Endpoints.Habits.HabitsApi;
using static HabitsApp.Api.IntegrationTests.Endpoints.Recording.ResultsApi;
using static HabitsApp.Api.IntegrationTests.Endpoints.Schedules.SchedulesApi;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Habits;

// Spec: v1-test-scenarios / slice 6 — editing habits.
// PUT /api/habits/{habitId} (root id) with the full new state, like POST: { "name", "kind", "settings" }.
// An edit updates the current version in place unless a result has been recorded since that version was created;
// then it makes a new version (same root id, parent = the old version, which is marked superseded).
// Answers 200 with the habit, shaped like GET /api/habits/{habitId}. "Today" is the profile's (America/New_York).
public class HabitEditTests(HabitsApiFactory factory) : ApiTest(factory)
{
    private sealed record VersionRow(
        Guid Id,
        Guid? ParentId,
        string Name,
        string Settings,
        bool Superseded
    );

    private const string Pages = """{"step":1,"min":0,"max":50,"unit":"pages"}""";
    private const string Lunch = """{"options":[{"emoji":"🥗","name":"Salad"},{"emoji":"🍔"},{"emoji":"🍕"}]}""";

    private static string Habit(string name, string kind, string settings) =>
        $$"""{"name":"{{name}}","kind":"{{kind}}","settings":{{settings}}}""";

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

    // ---- in place: nothing recorded yet ----------------------------------------------------------
    // With no results, nothing depends on the habit's old name or meaning: every edit updates its one row.

    [Fact]
    public async Task Renaming_a_habit_with_no_results_updates_it_in_place()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Raed");

        var habit = await ReadHabit(await PutHabit(client, read, Habit("Read", "toggle", """{"mark":"✓"}""")));

        Assert.Equal((read, "Read"), (habit.Id, habit.Name));
        Assert.Equal("Read", (await ReadHabit(await GetHabit(client, read))).Name);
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

        var habit = await ReadHabit(await PutHabit(client, pages,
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

        var habit = await ReadHabit(await PutHabit(client, lunch,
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

        var habit = await ReadHabit(await PutHabit(client, pages,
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

        var habit = await ReadHabit(await PutHabit(client, pages, Habit("  Reading  ", "number", """{"step":1,"unit":"  "}""")));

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

        var habit = await ReadHabit(await PutHabit(client, pages, Habit(" Pages ", "number", Pages)));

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

        var habit = await ReadHabit(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✗"}""")));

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

        await ReadHabit(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✓"}""")));

        var listed = await client.GetAsync("/api/schedules", Ct);
        var schedule = JsonDocument.Parse(await listed.Content.ReadAsStringAsync(Ct)).RootElement[0];
        Assert.Equal(1, schedule.GetProperty("revision").GetInt32());
        Assert.Equal("Reading", schedule.GetProperty("habits")[0].GetProperty("name").GetString());
    }

    // ---- new versions: once something is recorded ------------------------------------------------
    // A result recorded since the current version was created means that version is in use: any edit, a rename
    // included, makes a new version, and the old one keeps its name and settings for the cycles that used it.
    // (Cleared results don't count.) The habit keeps its id (the root id) throughout.

    private static readonly DateOnly Wed18 = new(2026, 11, 18);

    // Today Wed 18 Nov; the habits in a weekly schedule from Mon 16, so today can be recorded.
    private static async Task InWeeklySchedule(HttpClient client, params Guid[] habits)
    {
        var items = string.Join(",", habits.Select(h => $$"""{"habitId":"{{h}}"}"""));
        await Saved(await PutSchedules(client, Save(
            $$"""{"name":"Weekly","start":"2026-11-16","cycleLength":7,"habits":[{{items}}]}""")));
    }

    // A toggle in a weekly schedule, recorded today.
    private async Task<(HttpClient Client, Guid Habit)> RecordedToggle(string name)
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var habit = await CreateHabit(client, name);
        await InWeeklySchedule(client, habit);
        await Recorded(await PutResult(client, habit, Wed18, """{"toggled":true}"""));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        return (client, habit);
    }

    [Fact]
    public async Task Renaming_a_habit_with_a_result_makes_a_new_version()
    {
        var (client, read) = await RecordedToggle("Read");

        var habit = await ReadHabit(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✓"}""")));

        Assert.Equal((read, "Reading"), (habit.Id, habit.Name));
        var versions = await Versions(read);
        Assert.Equal(2, versions.Count);
        Assert.Equal((read, (Guid?)null, "Read", true), (versions[0].Id, versions[0].ParentId, versions[0].Name, versions[0].Superseded));
        Assert.NotEqual(read, versions[1].Id);
        Assert.Equal(((Guid?)read, "Reading", false), (versions[1].ParentId, versions[1].Name, versions[1].Superseded));
    }

    // Even a change to how it looks: the cycles that used the old version keep showing it as it was.
    [Fact]
    public async Task Changing_only_the_mark_after_a_result_makes_a_new_version_too()
    {
        var (client, junk) = await RecordedToggle("Junk food");

        await ReadHabit(await PutHabit(client, junk, Habit("Junk food", "toggle", """{"mark":"✗"}""")));

        var versions = await Versions(junk);
        Assert.Equal(2, versions.Count);
        AssertJson("""{"mark":"✓"}""", versions[0].Settings);
        AssertJson("""{"mark":"✗"}""", versions[1].Settings);
    }

    // A rename and a new range together: one new version holding both.
    [Fact]
    public async Task A_mixed_edit_after_a_result_makes_one_new_version()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var pages = await CreateHabit(client, "Pages", "number", Pages);
        await InWeeklySchedule(client, pages);
        await Recorded(await PutResult(client, pages, Wed18, """{"number":20}"""));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));

        var habit = await ReadHabit(await PutHabit(client, pages,
            Habit("Reading", "number", """{"step":1,"min":0,"max":100,"unit":"pages"}""")));

        AssertJson("""{"step":1,"min":0,"max":100,"unit":"pages","displayType":"entry"}""", habit.Settings);
        var versions = await Versions(pages);
        Assert.Equal(2, versions.Count);
        Assert.Equal(("Pages", "Reading"), (versions[0].Name, versions[1].Name));
        AssertJson("""{"step":1,"min":0,"max":50,"unit":"pages","displayType":"entry"}""", versions[0].Settings);
    }

    // The new version has nothing recorded under it yet, so a second edit fixes it in place.
    [Fact]
    public async Task A_second_edit_with_nothing_recorded_since_updates_the_new_version_in_place()
    {
        var (client, read) = await RecordedToggle("Read");
        await ReadHabit(await PutHabit(client, read, Habit("Reding", "toggle", """{"mark":"✓"}""")));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));

        await ReadHabit(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✓"}""")));

        Assert.Equal(["Read", "Reading"], (await Versions(read)).Select(v => v.Name));
    }

    // Recorded again after the second version (re-recording a day counts: it changes the result): a third version,
    // each pointing at the one before.
    [Fact]
    public async Task Another_result_after_a_version_means_the_next_edit_makes_another()
    {
        var (client, read) = await RecordedToggle("Read");
        await ReadHabit(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✓"}""")));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));

        await ReadHabit(await PutHabit(client, read, Habit("Reading books", "toggle", """{"mark":"✓"}""")));

        var versions = await Versions(read);
        Assert.Equal(["Read", "Reading", "Reading books"], versions.Select(v => v.Name));
        Assert.Equal(new Guid?[] { null, versions[0].Id, versions[1].Id }, versions.Select(v => v.ParentId));
        Assert.Equal(new[] { true, true, false }, versions.Select(v => v.Superseded));
    }

    // A result that was recorded and then cleared doesn't count: nothing depends on the old version.
    [Fact]
    public async Task A_cleared_result_doesnt_count()
    {
        var (client, read) = await RecordedToggle("Raed");
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteResult(client, read, Wed18)).StatusCode);

        await ReadHabit(await PutHabit(client, read, Habit("Read", "toggle", """{"mark":"✓"}""")));

        Assert.Equal("Read", Assert.Single(await Versions(read)).Name);
    }

    // An edit that changes nothing writes nothing, results or not.
    [Fact]
    public async Task An_edit_that_changes_nothing_makes_no_version()
    {
        var (client, read) = await RecordedToggle("Read");

        await ReadHabit(await PutHabit(client, read, Habit("Read", "toggle", """{"mark":"✓"}""")));

        Assert.Single(await Versions(read));
    }

    // The habit's results keep pointing at the habit (its root id), so they're all still there after a new version.
    [Fact]
    public async Task Results_are_untouched_by_a_new_version()
    {
        var (client, read) = await RecordedToggle("Read");

        await ReadHabit(await PutHabit(client, read, Habit("Reading", "toggle", """{"mark":"✓"}""")));

        var result = Assert.Single(await GetResults(client, "2026-11-16", "2026-11-22"));
        Assert.Equal((read, Wed18), (result.HabitId, result.Date));
    }
}
