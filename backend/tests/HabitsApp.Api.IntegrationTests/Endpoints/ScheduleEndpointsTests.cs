using System.Net;
using System.Net.Http.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HabitsApp.Api.IntegrationTests.Endpoints;

// Spec: v1-test-scenarios / slice 3 — schedules: schedules, start & length.
// GET returns active schedules, oldest first:
//   { "id", "revision", "name", "cycleLength", "currentCycle": { "first", "last" }, "started" }
// PUT (edit-mode Save) sends only the changed schedules:
//   { "schedules": [ { "name", "start", "cycleLength" },                      ← new schedule
//                    { "id", "revision", "name", "start", "cycleLength" },    ← edit
//                    { "id", "revision", "deleted": true } ] }                ← delete
// and answers with the full list, exactly like GET. "Today" is the profile's (America/New_York).
public class ScheduleEndpointsTests(HabitsApiFactory factory) : ApiTest(factory)
{
    private sealed record CycleBody(
        DateOnly First,
        DateOnly Last
    );

    private sealed record ScheduleBody(
        Guid Id,
        int Revision,
        string Name,
        int CycleLength,
        CycleBody CurrentCycle,
        bool Started
    );

    // Noon in New York on the given day, so "today" for the profile is that day.
    private void Today(int year, int month, int day) =>
        Factory.Clock.Set(new DateTimeOffset(year, month, day, 17, 0, 0, TimeSpan.Zero));

    private static Task<HttpResponseMessage> PutSchedules(HttpClient client, string json) =>
        SendJson(client, HttpMethod.Put, "/api/schedules", json);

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

    private static string NewSchedule(string name, string start, int cycleLength) =>
        $$"""{"schedules":[{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}}}]}""";

    // ---- GET /api/schedules ----------------------------------------------------------------

    [Fact]
    public async Task A_new_user_has_no_schedules()
    {
        var client = await NewUser();

        Assert.Empty(await ListSchedules(client));
    }

    // ---- PUT /api/schedules: creating schedules -------------------------------------------------

    [Fact]
    public async Task A_new_schedule_is_created_and_then_listed()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Schedule 1", "2026-11-16", 7))));

        Assert.NotEqual(Guid.Empty, saved.Id);
        Assert.Equal(1, saved.Revision);
        Assert.Equal("Schedule 1", saved.Name);
        Assert.Equal(7, saved.CycleLength);
        Assert.Equal(new CycleBody(new(2026, 11, 16), new(2026, 11, 22)), saved.CurrentCycle);
        Assert.True(saved.Started);
        Assert.Equal(saved, Assert.Single(await ListSchedules(client)));
    }

    // Weekly, anchored Mon 2 Nov, asked Wed 18 Nov → the cycle Mon 16 – Sun 22.
    [Fact]
    public async Task A_weekly_schedule_shows_the_week_containing_today()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 16), new(2026, 11, 22)), saved.CurrentCycle);
        Assert.True(saved.Started);
    }

    // 9 days, anchored Thu 4 Jun, asked Sat 13 Jun → the cycle Sat 13 – Sun 21.
    [Fact]
    public async Task A_nine_day_schedule_shows_the_cycle_containing_today()
    {
        Today(2026, 6, 13);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Nine", "2026-06-04", 9))));

        Assert.Equal(new CycleBody(new(2026, 6, 13), new(2026, 6, 21)), saved.CurrentCycle);
    }

    [Fact]
    public async Task A_future_schedule_shows_its_first_cycle_and_has_not_started()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Later", "2026-11-30", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 30), new(2026, 12, 6)), saved.CurrentCycle);
        Assert.False(saved.Started);
    }

    // The first day counts as started (today in the profile's time zone, not UTC).
    [Fact]
    public async Task A_schedule_starting_today_has_started()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Today", "2026-11-18", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 18), new(2026, 11, 24)), saved.CurrentCycle);
        Assert.True(saved.Started);
    }

    [Fact]
    public async Task Schedules_are_listed_oldest_first()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        foreach (var name in new[] { "First", "Second", "Third" })
        {
            await Saved(await PutSchedules(client, NewSchedule(name, "2026-11-16", 7)));
            Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var names = (await ListSchedules(client)).Select(s => s.Name);

        Assert.Equal(["First", "Second", "Third"], names);
    }

    [Fact]
    public async Task Several_new_schedules_in_one_save_keep_the_order_sent()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = await Saved(await PutSchedules(client, """
            {"schedules":[
              {"name":"Mornings","start":"2026-11-16","cycleLength":7},
              {"name":"Evenings","start":"2026-11-16","cycleLength":7}
            ]}
            """));

        Assert.Equal(["Mornings", "Evenings"], saved.Select(s => s.Name));
        Assert.Equal(["Mornings", "Evenings"], (await ListSchedules(client)).Select(s => s.Name));
    }

    [Fact]
    public async Task Other_users_schedules_never_appear()
    {
        Today(2026, 11, 18);
        var alice = await NewUser();
        var bob = await NewUser();
        var aliceSchedule = Assert.Single(await Saved(await PutSchedules(alice, NewSchedule("Alice's", "2026-11-16", 7))));

        var bobsSave = await Saved(await PutSchedules(bob, NewSchedule("Bob's", "2026-11-16", 7)));

        // Assert.Equal compares whole sequences: exactly these ids, nothing extra.
        var bobSchedule = Assert.Single(bobsSave);
        Assert.Equal([aliceSchedule.Id], (await ListSchedules(alice)).Select(s => s.Id));
        Assert.Equal([bobSchedule.Id], (await ListSchedules(bob)).Select(s => s.Id));
    }

    [Fact]
    public async Task Get_without_a_token_is_401()
    {
        var response = await Factory.CreateClient().GetAsync("/api/schedules", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Put_without_a_token_is_401()
    {
        var response = await PutSchedules(Factory.CreateClient(), NewSchedule("Schedule 1", "2026-11-16", 7));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // "Today" needs the profile's time zone, so there's nothing to show before first visit.
    [Fact]
    public async Task Get_before_the_profile_exists_is_404()
    {
        var client = UserWithoutProfile();

        var response = await client.GetAsync("/api/schedules", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Put_before_the_profile_exists_is_404()
    {
        var client = UserWithoutProfile();

        var response = await PutSchedules(client, NewSchedule("Schedule 1", "2026-11-16", 7));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- PUT /api/schedules: editing a schedule ---------------------------------------------------

    // An edit sends the schedule's id, the revision it was based on, and its full new state;
    // "start" is the current cycle's first day after the edit.
    private static string Edit(ScheduleBody schedule, string name, string start, int cycleLength) =>
        $$"""{"schedules":[{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}}}]}""";

    private sealed record VersionRow(
        Guid Id,
        Guid? ParentId,
        string Name,
        DateOnly EffectiveFrom,
        int CycleLengthDays
    );

    // Every version of a schedule, oldest first, read straight from the table (versions aren't part of the API).
    private static async Task<List<VersionRow>> Versions(Guid scheduleId)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        return await db.Database.SqlQuery<VersionRow>($"""
            SELECT id AS "Id", parent_id AS "ParentId", name AS "Name",
                   effective_from AS "EffectiveFrom", cycle_length_days AS "CycleLengthDays"
            FROM habits.schedule_versions WHERE schedule_id = {scheduleId}
            ORDER BY effective_from
            """).ToListAsync(Ct);
    }

    [Fact]
    public async Task A_rename_mid_cycle_makes_a_new_version_from_this_cycles_first_day()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));

        var renamed = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Work week", "2026-11-16", 7))));

        Assert.Equal(schedule.Id, renamed.Id);
        Assert.Equal(2, renamed.Revision);
        Assert.Equal("Work week", renamed.Name);
        Assert.Equal(new CycleBody(new(2026, 11, 16), new(2026, 11, 22)), renamed.CurrentCycle);
        var versions = await Versions(schedule.Id);
        Assert.Equal(2, versions.Count);
        Assert.Equal(("Weekly", new DateOnly(2026, 11, 2), 7), (versions[0].Name, versions[0].EffectiveFrom, versions[0].CycleLengthDays));
        Assert.Equal(("Work week", new DateOnly(2026, 11, 16), 7), (versions[1].Name, versions[1].EffectiveFrom, versions[1].CycleLengthDays));
        Assert.Equal(versions[0].Id, versions[1].ParentId);
    }

    [Fact]
    public async Task A_length_change_mid_cycle_applies_from_this_cycles_first_day()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));

        var shorter = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Weekly", "2026-11-16", 5))));

        Assert.Equal(5, shorter.CycleLength);
        Assert.Equal(new CycleBody(new(2026, 11, 16), new(2026, 11, 20)), shorter.CurrentCycle);
        var versions = await Versions(schedule.Id);
        Assert.Equal([7, 5], versions.Select(v => v.CycleLengthDays));
        Assert.Equal(new DateOnly(2026, 11, 2), versions[0].EffectiveFrom);
    }

    // One version per cycle: a second save in the same cycle changes that cycle's version.
    [Fact]
    public async Task A_second_edit_in_the_same_cycle_updates_that_cycles_version_in_place()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));
        var first = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Work week", "2026-11-16", 7))));

        var second = Assert.Single(await Saved(await PutSchedules(client, Edit(first, "Office", "2026-11-16", 7))));

        Assert.Equal(3, second.Revision);
        Assert.Equal("Office", second.Name);
        Assert.Equal(["Weekly", "Office"], (await Versions(schedule.Id)).Select(v => v.Name));
    }

    [Fact]
    public async Task Edits_in_different_cycles_each_make_their_own_version()
    {
        Today(2026, 11, 10);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));
        var inSecondWeek = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Week 2", "2026-11-09", 7))));

        Today(2026, 11, 18);
        await Saved(await PutSchedules(client, Edit(inSecondWeek, "Week 3", "2026-11-16", 7)));

        var versions = await Versions(schedule.Id);
        Assert.Equal(["Weekly", "Week 2", "Week 3"], versions.Select(v => v.Name));
        Assert.Equal(new DateOnly[] { new(2026, 11, 2), new(2026, 11, 9), new(2026, 11, 16) }, versions.Select(v => v.EffectiveFrom));
        Assert.Equal(new Guid?[] { null, versions[0].Id, versions[1].Id }, versions.Select(v => v.ParentId));
    }

    // Until a schedule starts, its first cycle is the one being edited, so the first version changes in place.
    [Fact]
    public async Task Editing_a_schedule_that_has_not_started_updates_its_first_version()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Later", "2026-11-30", 7))));

        var edited = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "December", "2026-11-30", 7))));

        Assert.Equal(2, edited.Revision);
        Assert.False(edited.Started);
        var version = Assert.Single(await Versions(schedule.Id));
        Assert.Equal(("December", new DateOnly(2026, 11, 30)), (version.Name, version.EffectiveFrom));
    }

    // ---- PUT /api/schedules: moving the start -----------------------------------------------
    // Today is Wed 18 Nov; the weekly schedule is anchored Mon 2 Nov, so its current cycle is Mon 16 – Sun 22.

    private async Task<(HttpClient Client, ScheduleBody Schedule)> WeeklyScheduleFromMon2Nov()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-02", 7))));
        return (client, schedule);
    }

    // Mon 16 → Tue 17: the new version starts Tue 17; Mon 16 stays with the old version as a 1-day leftover.
    [Fact]
    public async Task Moving_the_start_later_makes_a_new_version_from_the_new_start()
    {
        var (client, schedule) = await WeeklyScheduleFromMon2Nov();

        var moved = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Weekly", "2026-11-17", 7))));

        Assert.Equal(2, moved.Revision);
        Assert.Equal(new CycleBody(new(2026, 11, 17), new(2026, 11, 23)), moved.CurrentCycle);
        Assert.Equal(new DateOnly[] { new(2026, 11, 2), new(2026, 11, 17) },
            (await Versions(schedule.Id)).Select(v => v.EffectiveFrom));
    }

    // Mon 16 → Thu 19, past today: the leftover days (Mon 16 – Wed 18) stay with the old version,
    // but the schedule shows the upcoming version, with its new name and first cycle, as not started yet.
    [Fact]
    public async Task Moving_the_start_past_today_shows_the_upcoming_version()
    {
        var (client, schedule) = await WeeklyScheduleFromMon2Nov();

        var moved = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Renamed", "2026-11-19", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 19), new(2026, 11, 25)), moved.CurrentCycle);
        Assert.Equal("Renamed", moved.Name);
        Assert.False(moved.Started);
        Assert.Equal(moved, Assert.Single(await ListSchedules(client)));
        Assert.Equal(new DateOnly[] { new(2026, 11, 2), new(2026, 11, 19) },
            (await Versions(schedule.Id)).Select(v => v.EffectiveFrom));
    }

    // Mon 16 → Sat 14: the new start takes over the previous cycle's last two days.
    [Fact]
    public async Task Moving_the_start_earlier_takes_over_the_previous_cycles_last_days()
    {
        var (client, schedule) = await WeeklyScheduleFromMon2Nov();

        var moved = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Weekly", "2026-11-14", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 14), new(2026, 11, 20)), moved.CurrentCycle);
        Assert.Equal(new DateOnly[] { new(2026, 11, 2), new(2026, 11, 14) },
            (await Versions(schedule.Id)).Select(v => v.EffectiveFrom));
    }

    [Fact]
    public async Task The_start_cannot_move_earlier_than_the_previous_versions_start()
    {
        var (client, schedule) = await WeeklyScheduleFromMon2Nov();

        var response = await PutSchedules(client, Edit(schedule, "Weekly", "2026-11-01", 7));

        await AssertValidationError(response, "schedules[0].start");
        Assert.Equal([1], (await ListSchedules(client)).Select(s => s.Revision));
        Assert.Single(await Versions(schedule.Id));
    }

    // Until a schedule starts, its first version is the one being edited, so the start just moves.
    [Fact]
    public async Task Moving_the_start_of_a_schedule_that_has_not_started_moves_its_first_version()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Later", "2026-11-30", 7))));

        var moved = Assert.Single(await Saved(await PutSchedules(client, Edit(schedule, "Later", "2026-12-02", 7))));

        Assert.Equal(new CycleBody(new(2026, 12, 2), new(2026, 12, 8)), moved.CurrentCycle);
        Assert.False(moved.Started);
        Assert.Equal(new DateOnly(2026, 12, 2), Assert.Single(await Versions(schedule.Id)).EffectiveFrom);
    }

    // ---- PUT /api/schedules: deleting, concurrency and limits -------------------------------

    private static string EditItem(ScheduleBody schedule, string name) =>
        $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"{{name}}","start":"{{schedule.CurrentCycle.First:yyyy-MM-dd}}","cycleLength":{{schedule.CycleLength}}}""";

    private static string DeleteItem(ScheduleBody schedule) =>
        $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"deleted":true}""";

    private static string Save(params string[] items) => $$"""{"schedules":[{{string.Join(",", items)}}]}""";

    private async Task<(HttpClient Client, ScheduleBody A, ScheduleBody B)> TwoSchedules()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedules = await Saved(await PutSchedules(client, """
            {"schedules":[
              {"name":"A","start":"2026-11-16","cycleLength":7},
              {"name":"B","start":"2026-11-16","cycleLength":7}
            ]}
            """));
        return (client, schedules[0], schedules[1]);
    }

    [Fact]
    public async Task Deleting_a_schedule_removes_it_and_keeps_its_history()
    {
        var (client, a, b) = await TwoSchedules();

        var saved = await Saved(await PutSchedules(client, Save(DeleteItem(a))));

        Assert.Equal([b.Id], saved.Select(s => s.Id));
        Assert.Equal([b.Id], (await ListSchedules(client)).Select(s => s.Id));
        Assert.Single(await Versions(a.Id));
    }

    // All or nothing: one stale revision rejects the whole save, including the other schedule's change.
    [Fact]
    public async Task A_stale_revision_on_any_schedule_is_409_and_nothing_in_the_save_is_kept()
    {
        var (client, a, b) = await TwoSchedules();
        await Saved(await PutSchedules(client, Save(EditItem(a, "A renamed"))));   // a is now revision 2

        var response = await PutSchedules(client, Save(EditItem(a, "A renamed again"), EditItem(b, "B renamed")));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var schedules = await ListSchedules(client);
        Assert.Equal(["A renamed", "B"], schedules.Select(s => s.Name));
        Assert.Equal([2, 1], schedules.Select(s => s.Revision));
    }

    [Fact]
    public async Task Deleting_with_a_stale_revision_is_409()
    {
        var (client, a, _) = await TwoSchedules();
        await Saved(await PutSchedules(client, Save(EditItem(a, "A renamed"))));

        var response = await PutSchedules(client, Save(DeleteItem(a)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(2, (await ListSchedules(client)).Count);
    }

    [Fact]
    public async Task A_schedule_left_out_of_the_save_keeps_its_revision()
    {
        var (client, a, b) = await TwoSchedules();

        var saved = await Saved(await PutSchedules(client, Save(EditItem(a, "A renamed"))));

        Assert.Equal([2, 1], saved.Select(s => s.Revision));
        Assert.Equal(b, saved[1]);
    }

    [Fact]
    public async Task Someone_elses_schedule_is_404_and_nothing_in_the_save_is_kept()
    {
        Today(2026, 11, 18);
        var alice = await NewUser();
        var bob = await NewUser();
        var alicesSchedule = Assert.Single(await Saved(await PutSchedules(alice, NewSchedule("Alice's", "2026-11-16", 7))));

        var response = await PutSchedules(bob, Save(
            """{"name":"Bob's","start":"2026-11-16","cycleLength":7}""",
            EditItem(alicesSchedule, "Taken")));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await ListSchedules(bob));
        Assert.Equal(alicesSchedule, Assert.Single(await ListSchedules(alice)));
    }

    [Fact]
    public async Task A_schedule_that_does_not_exist_is_404()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var response = await PutSchedules(client, Save(
            $$"""{"id":"{{Guid.NewGuid()}}","revision":1,"name":"Ghost","start":"2026-11-16","cycleLength":7}"""));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task An_empty_save_changes_nothing()
    {
        var (client, a, b) = await TwoSchedules();

        var saved = await Saved(await PutSchedules(client, """{"schedules":[]}"""));

        Assert.Equal([a, b], saved);
    }

    // A sample of each mistake; ScheduleRulesTests covers every rule. Errors name the schedule's place in the save.
    [Theory]
    [InlineData("""{"name":"","start":"2026-11-16","cycleLength":7}""", "schedules[0].name")]
    [InlineData("""{"start":"2026-11-16","cycleLength":7}""", "schedules[0].name")]
    [InlineData("""{"name":"Twenty-one characters","start":"2026-11-16","cycleLength":7}""", "schedules[0].name")]
    [InlineData("""{"name":"Zero","start":"2026-11-16","cycleLength":0}""", "schedules[0].cycleLength")]
    [InlineData("""{"name":"Too long","start":"2026-11-16","cycleLength":367}""", "schedules[0].cycleLength")]
    [InlineData("""{"name":"No start","cycleLength":7}""", "schedules[0].start")]
    public async Task An_invalid_new_schedule_is_400_naming_the_field_and_saves_nothing(string item, string field)
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var response = await PutSchedules(client, Save(item));

        await AssertValidationError(response, field);
        Assert.Empty(await ListSchedules(client));
    }

    [Fact]
    public async Task One_invalid_schedule_rejects_the_whole_save()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var response = await PutSchedules(client, Save(
            """{"name":"Fine","start":"2026-11-16","cycleLength":7}""",
            """{"name":"","start":"2026-11-16","cycleLength":7}"""));

        await AssertValidationError(response, "schedules[1].name");
        Assert.Empty(await ListSchedules(client));
    }

    // An edit or delete must say which revision it was based on; without one there's nothing to check staleness against.
    [Theory]
    [InlineData("edit")]
    [InlineData("delete")]
    public async Task A_change_without_a_revision_is_400_and_saves_nothing(string change)
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var schedule = Assert.Single(await Saved(await PutSchedules(client, NewSchedule("Weekly", "2026-11-16", 7))));
        var item = change == "edit"
            ? $$"""{"id":"{{schedule.Id}}","name":"Renamed","start":"2026-11-16","cycleLength":7}"""
            : $$"""{"id":"{{schedule.Id}}","deleted":true}""";

        var response = await PutSchedules(client, Save(item));

        await AssertValidationError(response, "schedules[0].revision");
        var unchanged = Assert.Single(await ListSchedules(client));
        Assert.Equal(("Weekly", 1), (unchanged.Name, unchanged.Revision));
    }

    private static string NewSchedules(int count) =>
        Save([.. Enumerable.Range(1, count).Select(i => $$"""{"name":"Schedule {{i}}","start":"2026-11-16","cycleLength":7}""")]);

    [Fact]
    public async Task A_sixth_active_schedule_is_400_and_saves_nothing()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        await Saved(await PutSchedules(client, NewSchedules(5)));

        var response = await PutSchedules(client, NewSchedule("Sixth", "2026-11-16", 7));

        await AssertValidationError(response, "schedules");
        Assert.Equal(5, (await ListSchedules(client)).Count);
    }

    [Fact]
    public async Task Deleted_schedules_do_not_count_toward_the_limit()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var five = await Saved(await PutSchedules(client, NewSchedules(5)));

        var saved = await Saved(await PutSchedules(client, Save(
            DeleteItem(five[0]),
            """{"name":"Replacement","start":"2026-11-16","cycleLength":7}""")));

        Assert.Equal(["Schedule 2", "Schedule 3", "Schedule 4", "Schedule 5", "Replacement"], saved.Select(s => s.Name));
    }

    // Two saves racing to add a schedule could pick the same next position; the database refuses the second.
    // (The endpoint turns that refusal into a 409; the race itself can't be staged reliably in a test.)
    [Fact]
    public async Task Two_active_schedules_cannot_share_a_position()
    {
        var (_, a, b) = await TwoSchedules();
        await using var db = DatabaseFixture.CreateDbContext();

        var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE habits.schedules SET position = (SELECT position FROM habits.schedules WHERE id = {a.Id}) WHERE id = {b.Id}",
            Ct));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, error.SqlState);
    }

    // ---- unknown fields --------------------------------------------------------------------
    // A field the API doesn't know is a 400 naming it by its path, never silently ignored (decided Dec 25, PR #41 phase 2).

    [Theory]
    [InlineData("""{"schedules":[{"name":"Weekly","start":"2026-11-16","cycleLength":7}],"extra":true}""", "extra")]
    [InlineData("""{"schedules":[{"name":"Weekly","start":"2026-11-16","cycleLength":7,"nmae":"Typo"}]}""", "schedules[0].nmae")]
    [InlineData("""{"schedules":[{"name":"Fine","start":"2026-11-16","cycleLength":7},{"name":"Weekly","start":"2026-11-16","cycleLength":7,"colour":"red"}]}""",
        "schedules[1].colour")]
    public async Task An_unknown_field_in_a_save_is_400_naming_it_and_saves_nothing(string json, string field)
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var response = await PutSchedules(client, json);

        await AssertUnknownField(response, field);
        Assert.Empty(await ListSchedules(client));
    }
}
