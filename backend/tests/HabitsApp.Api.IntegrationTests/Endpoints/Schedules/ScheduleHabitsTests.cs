using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Schedules;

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

    // ---- removing, reviving, reordering, copying into a new version ----------------------------

    private static string DeleteItem(ScheduleBody schedule) =>
        $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"deleted":true}""";

    private sealed record AnyHabitRow(
        DateOnly EffectiveFrom,
        Guid HabitId,
        bool Removed
    );

    // Every habit row of the schedule, removed ones included, per version (oldest first, in order).
    private static async Task<List<(DateOnly, Guid, bool)>> AllHabitRows(Guid scheduleId)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        var rows = await db.Database.SqlQuery<AnyHabitRow>($"""
            SELECT v.effective_from AS "EffectiveFrom", hs.root_habit_id AS "HabitId", hs.deleted_at IS NOT NULL AS "Removed"
            FROM habits.habits_x_schedules hs
            JOIN habits.schedule_versions v ON v.id = hs.schedule_version_id
            WHERE v.schedule_id = {scheduleId}
            ORDER BY v.effective_from, hs.position, hs.root_habit_id
            """).ToListAsync(Ct);
        return [.. rows.Select(r => (r.EffectiveFrom, r.HabitId, r.Removed))];
    }

    [Fact]
    public async Task A_removed_habit_disappears_from_the_schedule_and_from_the_habits_schedules()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read), Habit(run)))))));

        var saved = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(schedule, Habits(Habit(read)))))));

        Assert.Equal([read], saved.Habits.Select(h => h.HabitId));
        Assert.Equal(schedule.Revision + 1, saved.Revision);
        Assert.Equal([read], Assert.Single(await ListSchedules(client)).Habits.Select(h => h.HabitId));
        Assert.Empty((await ListHabits(client)).Single(h => h.Id == run).Schedules);
    }

    // Removing is a soft delete: the row stays (its results will stay with it in slice 5).
    [Fact]
    public async Task Removing_a_habit_soft_deletes_its_row()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read), Habit(run)))))));

        await Saved(await PutSchedules(client, Save(EditItem(schedule, Habits(Habit(read))))));

        var monday16 = new DateOnly(2026, 11, 16);
        // Order of removed rows doesn't matter here: kept first, removed second.
        Assert.Equal(new (DateOnly, Guid, bool)[] { (monday16, read, false), (monday16, run, true) },
            (await AllHabitRows(schedule.Id)).OrderBy(r => r.Item3));
    }

    // Removed and added back within the same cycle: the same row comes back, it isn't duplicated.
    [Fact]
    public async Task Re_adding_a_habit_in_the_same_cycle_revives_its_row()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(run), Habit(read)))))));
        var removed = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(schedule, Habits(Habit(read)))))));

        var readded = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(removed, Habits(Habit(read), Habit(run)))))));

        Assert.Equal([read, run], readded.Habits.Select(h => h.HabitId));
        var rows = await AllHabitRows(schedule.Id);
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.False(r.Item3));
    }

    [Fact]
    public async Task Reordering_habits_changes_their_order()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var nap = await CreateHabit(client, "Nap");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read), Habit(run), Habit(nap)))))));

        var saved = Assert.Single(await Saved(await PutSchedules(client,
            Save(EditItem(schedule, Habits(Habit(nap), Habit(read), Habit(run)))))));

        Assert.Equal([nap, read, run], saved.Habits.Select(h => h.HabitId));
        Assert.Equal(schedule.Revision + 1, saved.Revision);
        Assert.Equal([nap, read, run], Assert.Single(await ListSchedules(client)).Habits.Select(h => h.HabitId));
        Assert.Equal(3, (await AllHabitRows(schedule.Id)).Count);
    }

    // Weekly from Mon 2 Nov, set up on the 2nd; renamed on Wed 18. The new version (from Mon 16) starts as a copy of
    // the first version's habits, removed days included; the first version's rows stay exactly as they were.
    [Fact]
    public async Task The_first_edit_in_a_new_cycle_copies_the_previous_versions_habits()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read, 6), Habit(run)))))));

        Today(2026, 11, 18);
        var current = Assert.Single(await ListSchedules(client));
        var renamed = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(current, habits: null, name: "Renamed")))));

        Assert.Equal([read, run], renamed.Habits.Select(h => h.HabitId));
        Assert.Equal([6], renamed.Habits[0].RemovedDays);
        var (monday2, monday16) = (new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 16));
        Assert.Equal(new (DateOnly, Guid)[] { (monday2, read), (monday2, run), (monday16, read), (monday16, run) },
            await HabitRows(schedule.Id));
    }

    [Fact]
    public async Task Changing_habits_in_a_new_cycle_leaves_the_previous_versions_rows_untouched()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read), Habit(run)))))));

        Today(2026, 11, 18);
        var current = Assert.Single(await ListSchedules(client));
        var saved = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(current, Habits(Habit(run)))))));

        Assert.Equal([run], saved.Habits.Select(h => h.HabitId));
        var (monday2, monday16) = (new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 16));
        Assert.Equal(new (DateOnly, Guid)[] { (monday2, read), (monday2, run), (monday16, run) }, await HabitRows(schedule.Id));
    }

    // Removed in one cycle, added back in a later one: it gets a fresh row in that cycle's version.
    [Fact]
    public async Task A_habit_added_back_in_a_later_cycle_gets_a_row_in_that_cycles_version()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read), Habit(run)))))));
        Today(2026, 11, 11);
        var week2 = Assert.Single(await Saved(await PutSchedules(client,
            Save(EditItem(Assert.Single(await ListSchedules(client)), Habits(Habit(read)))))));

        Today(2026, 11, 18);
        var week3 = Assert.Single(await Saved(await PutSchedules(client,
            Save(EditItem(Assert.Single(await ListSchedules(client)), Habits(Habit(read), Habit(run)))))));

        Assert.Equal([read], week2.Habits.Select(h => h.HabitId));
        Assert.Equal([read, run], week3.Habits.Select(h => h.HabitId));
        var (monday2, monday9, monday16) = (new DateOnly(2026, 11, 2), new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 16));
        Assert.Equal(new (DateOnly, Guid)[] { (monday2, read), (monday2, run), (monday9, read), (monday16, read), (monday16, run) },
            await HabitRows(schedule.Id));
    }

    [Fact]
    public async Task A_deleted_schedule_drops_out_of_a_habits_schedules()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedules = await Saved(await PutSchedules(client, Save(
            NewItem("Mornings", "2026-11-16", 7, Habits(Habit(read))),
            NewItem("Evenings", "2026-11-16", 7, Habits(Habit(read))))));

        await Saved(await PutSchedules(client, Save(DeleteItem(schedules[1]))));

        Assert.Equal([schedules[0].Id], (await ListHabits(client)).Single(h => h.Id == read).Schedules);
    }

    // ---- removed days --------------------------------------------------------------------------
    // Positions in the cycle, 0 = its first day. Sent ones are positions in the cycle as it is after the save.

    // An edit that changes the start and/or cycle length, habits left out (so they're carried over).
    private static string Reshape(ScheduleBody schedule, string start, int cycleLength) =>
        $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"{{schedule.Name}}","start":"{{start}}","cycleLength":{{cycleLength}}}""";

    [Fact]
    public async Task Removed_days_come_back_sorted_with_duplicates_collapsed()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");

        var saved = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read, 6, 5, 6)))))));

        Assert.Equal([5, 6], Assert.Single(saved.Habits).RemovedDays);
        Assert.Equal([5, 6], Assert.Single(Assert.Single(await ListSchedules(client)).Habits).RemovedDays);
    }

    // The error names the habit's place in the schedule's habit list.
    [Theory]
    [InlineData(7)]     // a weekly cycle's days are 0–6
    [InlineData(-1)]
    public async Task A_removed_day_outside_the_cycle_is_400_and_saves_nothing(int day)
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");

        var response = await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read, 0), Habit(run, 3, day)))));

        await AssertValidationError(response, "schedules[0].habits[1].removedDays");
        Assert.Empty(await ListSchedules(client));
    }

    // Weekly from Mon 16 (today Wed 18), Wednesday off ({2}). Moving the start to Tue 17 keeps Wednesday off: {1}.
    [Fact]
    public async Task Moving_the_start_later_keeps_removed_days_on_the_same_weekdays()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read, 2)))))));

        var moved = Assert.Single(await Saved(await PutSchedules(client, Save(Reshape(schedule, "2026-11-17", 7)))));

        Assert.Equal(new CycleBody(new(2026, 11, 17), new(2026, 11, 23)), moved.CurrentCycle);
        Assert.Equal([1], Assert.Single(moved.Habits).RemovedDays);
    }

    // Weekly from Mon 2 (today Wed 18), Wednesday off ({2}). Moving this cycle's start back to Sat 14: Sat is 0,
    // so Wednesday is 4.
    [Fact]
    public async Task Moving_the_start_earlier_keeps_removed_days_on_the_same_weekdays()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await Saved(await PutSchedules(client, Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read, 2))))));
        Today(2026, 11, 18);
        var schedule = Assert.Single(await ListSchedules(client));

        var moved = Assert.Single(await Saved(await PutSchedules(client, Save(Reshape(schedule, "2026-11-14", 7)))));

        Assert.Equal(new CycleBody(new(2026, 11, 14), new(2026, 11, 20)), moved.CurrentCycle);
        Assert.Equal([4], Assert.Single(moved.Habits).RemovedDays);
    }

    // Removed days sent in the same save as a start move are already in the new cycle's positions: not re-mapped.
    [Fact]
    public async Task Removed_days_sent_with_a_start_move_are_taken_as_sent()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read, 2)))))));

        var moved = Assert.Single(await Saved(await PutSchedules(client, Save(
            $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"Weekly","start":"2026-11-17","cycleLength":7,"habits":{{Habits(Habit(read, 2))}}}"""))));

        Assert.Equal([2], Assert.Single(moved.Habits).RemovedDays);
    }

    // 7 → 5 days, same start: positions 5 and 6 no longer exist, so they're dropped; 1 stays.
    [Fact]
    public async Task Shortening_the_cycle_drops_removed_days_that_no_longer_fit()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read, 1, 5, 6)))))));

        var shortened = Assert.Single(await Saved(await PutSchedules(client, Save(Reshape(schedule, "2026-11-16", 5)))));

        Assert.Equal([1], Assert.Single(shortened.Habits).RemovedDays);
    }

    [Fact]
    public async Task Lengthening_the_cycle_keeps_removed_days()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = Assert.Single(await Saved(await PutSchedules(client,
            Save(NewItem("Five days", "2026-11-16", 5, Habits(Habit(read, 1, 4)))))));

        var lengthened = Assert.Single(await Saved(await PutSchedules(client, Save(Reshape(schedule, "2026-11-16", 7)))));

        Assert.Equal([1, 4], Assert.Single(lengthened.Habits).RemovedDays);
    }

    // A later cycle's copy keeps the removed days as they were (same start, same length).
    [Fact]
    public async Task Removed_days_are_carried_into_a_new_cycles_version_unchanged()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await Saved(await PutSchedules(client, Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read, 5, 6))))));
        Today(2026, 11, 18);
        var schedule = Assert.Single(await ListSchedules(client));

        var renamed = Assert.Single(await Saved(await PutSchedules(client, Save(EditItem(schedule, habits: null, name: "Renamed")))));

        Assert.Equal([5, 6], Assert.Single(renamed.Habits).RemovedDays);
    }

    // ---- errors --------------------------------------------------------------------------------

    [Fact]
    public async Task The_same_habit_twice_in_a_schedule_is_400_and_saves_nothing()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");

        var response = await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read), Habit(read, 2)))));

        await AssertValidationError(response, "schedules[0].habits[1].habitId");
        Assert.Empty(await ListSchedules(client));
    }

    [Fact]
    public async Task A_habit_without_an_id_is_400()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var response = await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, """[{"removedDays":[1]}]""")));

        await AssertValidationError(response, "schedules[0].habits[0].habitId");
        Assert.Empty(await ListSchedules(client));
    }

    // 404, never 403, and the whole save is refused: the other schedule in it isn't created either.
    [Fact]
    public async Task Someone_elses_habit_is_404_and_nothing_in_the_save_is_kept()
    {
        Today(2026, 11, 18);
        var alice = await NewUser();
        var bob = await NewUser();
        var alicesHabit = await CreateHabit(alice, "Alice's");
        var bobsHabit = await CreateHabit(bob, "Bob's");

        var response = await PutSchedules(bob, Save(
            NewItem("Mine", "2026-11-16", 7, Habits(Habit(bobsHabit))),
            NewItem("Theirs", "2026-11-16", 7, Habits(Habit(alicesHabit)))));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await ListSchedules(bob));
    }

    [Fact]
    public async Task A_habit_that_does_not_exist_is_404()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var response = await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(Guid.NewGuid())))));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await ListSchedules(client));
    }

    // Deletes arrive in slice 7; here the habit is marked by hand.
    [Fact]
    public async Task A_deleted_habit_is_404()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await using (var db = DatabaseFixture.CreateDbContext())
            await db.Database.ExecuteSqlAsync($"UPDATE habits.habits SET deleted_at = now() WHERE root_id = {read}", Ct);

        var response = await PutSchedules(client,
            Save(NewItem("Weekly", "2026-11-16", 7, Habits(Habit(read)))));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await ListSchedules(client));
    }

    // ---- the previous cycle --------------------------------------------------------------------
    // For the read-only greyed days before the current cycle: its dates and the habits it had then.

    // Whether the raw GET response has a "previousCycle" at all for its only schedule (left out, not null).
    private static async Task<bool> HasPreviousCycle(HttpClient client)
    {
        var response = await client.GetAsync("/api/schedules", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        return json.RootElement[0].TryGetProperty("previousCycle", out _);
    }

    [Fact]
    public async Task A_schedule_in_its_first_cycle_has_no_previous_cycle()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-16", 7)));

        Assert.False(await HasPreviousCycle(client));
    }

    [Fact]
    public async Task A_schedule_that_has_not_started_has_no_previous_cycle()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        await Saved(await PutSchedules(client, NewSchedule("December", "2026-11-30", 7)));

        Assert.False(await HasPreviousCycle(client));
    }

    // Weekly from Mon 2 with [Read (Sunday off), Run]; today Wed 18, this cycle changed to [Run].
    // The previous cycle, Mon 9 – Sun 15, still shows what it had.
    [Fact]
    public async Task The_previous_cycle_shows_its_dates_and_the_habits_it_had()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        await Saved(await PutSchedules(client, Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read, 6), Habit(run))))));
        Today(2026, 11, 18);

        var saved = Assert.Single(await Saved(await PutSchedules(client,
            Save(EditItem(Assert.Single(await ListSchedules(client)), Habits(Habit(run)))))));

        Assert.Equal([run], saved.Habits.Select(h => h.HabitId));
        var previous = saved.PreviousCycle!;
        Assert.Equal((new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 15)), (previous.First, previous.Last));
        Assert.Equal([read, run], previous.Habits.Select(h => h.HabitId));
        Assert.Equal(["Read", "Run"], previous.Habits.Select(h => h.Name));
        Assert.Equal([6], previous.Habits[0].RemovedDays);
    }

    // Changed in week 2 (Mon 9) to [Read]: on Wed 18 the previous cycle is week 2, so it shows [Read].
    [Fact]
    public async Task The_previous_cycle_uses_the_version_in_effect_then()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        await Saved(await PutSchedules(client, Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read), Habit(run))))));
        Today(2026, 11, 11);
        await Saved(await PutSchedules(client, Save(EditItem(Assert.Single(await ListSchedules(client)), Habits(Habit(read))))));

        Today(2026, 11, 18);
        var schedule = Assert.Single(await ListSchedules(client));

        Assert.Equal([read], schedule.PreviousCycle!.Habits.Select(h => h.HabitId));
        Assert.Equal([read], schedule.Habits.Select(h => h.HabitId));   // carried into this cycle unchanged
    }

    // Start moved back from Mon 16 to Sat 14: the cycle before (Mon 9 …) was cut short and ends Fri 13.
    [Fact]
    public async Task A_previous_cycle_that_was_cut_short_shows_its_real_dates()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7)));
        Today(2026, 11, 18);

        var moved = Assert.Single(await Saved(await PutSchedules(client,
            Save(Reshape(Assert.Single(await ListSchedules(client)), "2026-11-14", 7)))));

        Assert.Equal((new DateOnly(2026, 11, 9), new DateOnly(2026, 11, 13)), (moved.PreviousCycle!.First, moved.PreviousCycle.Last));
    }

    // Start moved past today (Mon 16 → Thu 19): the schedule shows the upcoming version, and its previous cycle is the
    // leftover days right before it, today included (decided Dec 25).
    [Fact]
    public async Task While_the_upcoming_version_is_shown_the_previous_cycle_is_the_leftover_days()
    {
        Today(2026, 11, 2);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await Saved(await PutSchedules(client, Save(NewItem("Weekly", "2026-11-02", 7, Habits(Habit(read))))));
        Today(2026, 11, 18);

        var moved = Assert.Single(await Saved(await PutSchedules(client,
            Save(Reshape(Assert.Single(await ListSchedules(client)), "2026-11-19", 7)))));

        Assert.False(moved.Started);
        Assert.Equal((new DateOnly(2026, 11, 16), new DateOnly(2026, 11, 18)), (moved.PreviousCycle!.First, moved.PreviousCycle.Last));
        Assert.Equal([read], moved.PreviousCycle.Habits.Select(h => h.HabitId));
    }
}
