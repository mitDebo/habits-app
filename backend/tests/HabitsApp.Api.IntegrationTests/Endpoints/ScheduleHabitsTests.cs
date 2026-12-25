using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.IntegrationTests.Endpoints;

// Spec: v1-test-scenarios / slice 4 — habits in schedules.
// A save's schedule items may carry their habits, in order:
//   "habits": [ { "habitId", "removedDays": [ day-in-cycle positions, 0 = first day ] } ]
// Left out of an edit = unchanged; [] = none. GET /api/schedules lists each schedule's habits
//   { "habitId", "name", "kind", "settings", "removedDays" }
// and its "previousCycle" { "first", "last", "habits" } (left out when there isn't one).
// GET /api/habits lists, for each habit, the active schedules it's in. "Today" is the profile's (America/New_York).
public class ScheduleHabitsTests(HabitsApiFactory factory) : ScheduleApiTest(factory)
{
    private sealed record CycleBody(
        DateOnly First,
        DateOnly Last
    );

    private sealed record ScheduleHabitBody(
        Guid HabitId,
        string Name,
        string Kind,
        JsonElement Settings,
        List<int> RemovedDays
    );

    private sealed record PreviousCycleBody(
        DateOnly First,
        DateOnly Last,
        List<ScheduleHabitBody> Habits
    );

    private sealed record ScheduleBody(
        Guid Id,
        int Revision,
        string Name,
        int CycleLength,
        CycleBody CurrentCycle,
        bool Started,
        List<ScheduleHabitBody> Habits,
        PreviousCycleBody? PreviousCycle
    );

    private sealed record HabitBody(
        Guid Id,
        string Name,
        List<Guid> Schedules
    );

    private static async Task<List<ScheduleBody>> Saved(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ScheduleBody>>(Ct))!;
    }

    private static async Task<List<ScheduleBody>> ListSchedules(HttpClient client)
    {
        var response = await client.GetAsync("/api/schedules", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ScheduleBody>>(Ct))!;
    }

    private static async Task<List<HabitBody>> ListHabits(HttpClient client)
    {
        var response = await client.GetAsync("/api/habits", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<HabitBody>>(Ct))!;
    }

    // One habit in a save: its id and, when given, its removed days.
    private static string Habit(Guid habitId, params int[] removedDays) =>
        $$"""{"habitId":"{{habitId}}","removedDays":[{{string.Join(",", removedDays)}}]}""";

    private static string Habits(params string[] habits) => $"[{string.Join(",", habits)}]";

    // A new schedule item, with its habits.
    private static string NewItem(string name, string start, int cycleLength, string habits) =>
        $$"""{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}},"habits":{{habits}}}""";

    // An edit of a schedule as it stands, optionally renamed; habits = null leaves "habits" out of the edit.
    private static string EditItem(ScheduleBody schedule, string? habits, string? name = null) =>
        habits is null
            ? $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"{{name ?? schedule.Name}}","start":"{{schedule.CurrentCycle.First:yyyy-MM-dd}}","cycleLength":{{schedule.CycleLength}}}"""
            : $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"{{name ?? schedule.Name}}","start":"{{schedule.CurrentCycle.First:yyyy-MM-dd}}","cycleLength":{{schedule.CycleLength}},"habits":{{habits}}}""";

    private static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expected).RootElement, actual),
            $"Expected {expected} but got {actual.GetRawText()}");

    // ---- adding habits and reading them back -------------------------------------------------

    [Fact]
    public async Task A_new_schedule_can_start_with_habits_in_the_order_sent()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");

        var saved = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(run), Habit(read)))))));

        Assert.Equal([run, read], saved.Habits.Select(h => h.HabitId));
        Assert.Equal(["Run", "Read"], saved.Habits.Select(h => h.Name));
        var listed = Assert.Single(await ListSchedules(client));
        Assert.Equal([run, read], listed.Habits.Select(h => h.HabitId));
    }

    [Fact]
    public async Task A_schedules_habits_show_their_name_kind_current_settings_and_removed_days()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var created = await SendJson(client, HttpMethod.Post, "/api/habits",
            """{"name":"Pages","kind":"number","settings":{"step":1,"unit":"pages"}}""");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var pages = (await created.Content.ReadFromJsonAsync<HabitBody>(Ct))!.Id;

        var saved = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(pages, 5, 6)))))));

        var habit = Assert.Single(saved.Habits);
        Assert.Equal((pages, "Pages", "number"), (habit.HabitId, habit.Name, habit.Kind));
        AssertJson("""{"step":1,"unit":"pages","displayType":"entry"}""", habit.Settings);
        Assert.Equal([5, 6], habit.RemovedDays);
    }

    [Fact]
    public async Task A_new_schedule_without_habits_has_none()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-16", 7))));

        Assert.Empty(saved.Habits);
    }

    [Fact]
    public async Task Removed_days_left_out_mean_none()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");

        var saved = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, $$"""[{"habitId":"{{read}}"}]""")))));

        Assert.Empty(Assert.Single(saved.Habits).RemovedDays);
    }

    [Fact]
    public async Task Habits_can_be_added_to_an_existing_schedule()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-16", 7))));

        var saved = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(schedule, Habits(Habit(read)))))));

        Assert.Equal([read], saved.Habits.Select(h => h.HabitId));
        Assert.Equal(schedule.Revision + 1, saved.Revision);
        Assert.Equal([read], Assert.Single(await ListSchedules(client)).Habits.Select(h => h.HabitId));
    }

    // Weekly from Mon 2 Nov, today Wed 18: adding a habit makes this cycle's version (from Mon 16);
    // the first version (Mon 2 – Sun 15) never gets it.
    [Fact]
    public async Task Habits_added_mid_cycle_go_into_this_cycles_version_only()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));

        await Saved(await PutSchedules(client, Save(EditItem(schedule, Habits(Habit(read))))));

        Assert.Equal(new (DateOnly, Guid)[] { (new DateOnly(2026, 11, 16), read) }, await HabitRows(schedule.Id));
    }

    private sealed record HabitRow(
        DateOnly EffectiveFrom,
        Guid HabitId
    );

    // The schedule's active habit rows, per version, read straight from the table (oldest version first, in order).
    private static async Task<List<(DateOnly, Guid)>> HabitRows(Guid scheduleId)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        var rows = await db.Database.SqlQuery<HabitRow>($"""
            SELECT v.effective_from AS "EffectiveFrom", hs.root_habit_id AS "HabitId"
            FROM habits.habits_x_schedules hs
            JOIN habits.schedule_versions v ON v.id = hs.schedule_version_id
            WHERE v.schedule_id = {scheduleId} AND hs.deleted_at IS NULL
            ORDER BY v.effective_from, hs.position
            """).ToListAsync(Ct);
        return [.. rows.Select(r => (r.EffectiveFrom, r.HabitId))];
    }

    [Fact]
    public async Task Leaving_habits_out_of_an_edit_keeps_them()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read, 6)))))));

        var renamed = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(schedule, habits: null, name: "Renamed")))));

        Assert.Equal("Renamed", renamed.Name);
        var habit = Assert.Single(renamed.Habits);
        Assert.Equal(read, habit.HabitId);
        Assert.Equal([6], habit.RemovedDays);
    }

    [Fact]
    public async Task An_empty_habit_list_removes_them_all()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read), Habit(run)))))));

        var saved = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(schedule, Habits())))));

        Assert.Empty(saved.Habits);
        Assert.Empty(Assert.Single(await ListSchedules(client)).Habits);
    }

    // ---- a habit's schedules -------------------------------------------------------------------

    // Listed in the schedules' own order (oldest first); a habit in no schedule has none.
    [Fact]
    public async Task A_habit_lists_the_schedules_it_is_in()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var nap = await CreateHabit(client, "Nap");
        var schedules = await Saved(await PutSchedules(client, Save(
            NewItem("Mornings", "2026-11-16", 7, Habits(Habit(read), Habit(run))),
            NewItem("Evenings", "2026-11-16", 7, Habits(Habit(read))))));
        var (mornings, evenings) = (schedules[0].Id, schedules[1].Id);

        var habits = (await ListHabits(client)).ToDictionary(h => h.Id, h => h.Schedules);

        Assert.Equal([mornings, evenings], habits[read]);
        Assert.Equal([mornings], habits[run]);
        Assert.Empty(habits[nap]);
    }

    [Fact]
    public async Task The_single_habit_GET_lists_its_schedules_too()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read)))))));

        var response = await client.GetAsync($"/api/habits/{read}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([schedule.Id], (await response.Content.ReadFromJsonAsync<HabitBody>(Ct))!.Schedules);
    }
}
