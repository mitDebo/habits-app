using System.Net;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using static HabitsApp.Api.IntegrationTests.Endpoints.Habits.HabitsApi;
using static HabitsApp.Api.IntegrationTests.Endpoints.Recording.ResultsApi;
using static HabitsApp.Api.IntegrationTests.Endpoints.Schedules.SchedulesApi;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Habits;

// Spec: v1-test-scenarios / slice 7 — deleting habits.
// DELETE /api/habits/{habitId} (root id) → 204. A soft delete: every version in the habit's chain is marked deleted.
// The habit disappears everywhere (its list, its schedules, its results in GET /api/results), but nothing else is
// written: schedules keep their rows and revisions, and its results stay in the database. No undelete in v1.
// "Today" is the profile's (America/New_York).
public class HabitDeleteTests(HabitsApiFactory factory) : ApiTest(factory)
{
    private static readonly DateOnly Wed18 = new(2026, 11, 18);

    private sealed record VersionRow(bool Deleted);

    private sealed record ScheduleHabitRow(
        Guid HabitId,
        bool Removed
    );

    private sealed record ResultRow(bool Cleared);

    // Whether each version of the habit is marked deleted, read straight from the table.
    private static async Task<List<bool>> VersionsDeleted(Guid habitId)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        return (await db.Database.SqlQuery<VersionRow>($"""
            SELECT deleted_at IS NOT NULL AS "Deleted" FROM habits.habits WHERE root_id = {habitId} ORDER BY created_at
            """).ToListAsync(Ct)).Select(v => v.Deleted).ToList();
    }

    // Every habit row of the user's schedules, removed ones included, read straight from the table.
    private static async Task<List<ScheduleHabitRow>> ScheduleHabitRows(Guid scheduleId)
    {
        await using var db = DatabaseFixture.CreateDbContext();
        return await db.Database.SqlQuery<ScheduleHabitRow>($"""
            SELECT hs.root_habit_id AS "HabitId", hs.deleted_at IS NOT NULL AS "Removed"
            FROM habits.habits_x_schedules hs
            JOIN habits.schedule_versions v ON v.id = hs.schedule_version_id
            WHERE v.schedule_id = {scheduleId}
            ORDER BY v.effective_from, hs.position
            """).ToListAsync(Ct);
    }

    // The habits in a weekly schedule starting on the given Monday; returns the schedule.
    private static async Task<ScheduleBody> WeeklySchedule(HttpClient client, string start, params Guid[] habits)
    {
        var items = string.Join(",", habits.Select(h => $$"""{"habitId":"{{h}}"}"""));
        return Assert.Single(await Saved(await PutSchedules(client, Save(
            $$"""{"name":"Weekly","start":"{{start}}","cycleLength":7,"habits":[{{items}}]}"""))));
    }

    // ---- deleting, and where it disappears -------------------------------------------------------

    [Fact]
    public async Task Deleting_a_habit_is_204()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");

        var response = await DeleteHabit(client, read);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    // A habit with two versions (a result, then a rename): both are marked deleted.
    [Fact]
    public async Task Every_version_of_the_habit_is_marked_deleted()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await WeeklySchedule(client, "2026-11-16", read);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await ReadHabit(await PutHabit(client, read, """{"name":"Reading","kind":"toggle"}"""));
        Assert.Equal(new[] { false, false }, await VersionsDeleted(read));

        await DeleteHabit(client, read);

        Assert.Equal(new[] { true, true }, await VersionsDeleted(read));
    }

    [Fact]
    public async Task A_deleted_habit_is_gone_from_the_list_and_its_own_GET()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");

        await DeleteHabit(client, read);

        Assert.Equal([run], (await ListHabits(client)).Select(h => h.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await GetHabit(client, read)).StatusCode);
    }

    // Weekly from Mon 9 with Read and Run, set up on Mon 9; today Wed 18. Read goes from both cycles shown.
    [Fact]
    public async Task A_deleted_habit_is_gone_from_its_schedules_current_and_previous_cycle()
    {
        Today(2026, 11, 9);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        await WeeklySchedule(client, "2026-11-09", read, run);
        Today(2026, 11, 18);

        await DeleteHabit(client, read);

        var schedule = Assert.Single(await ListSchedules(client));
        Assert.Equal([run], schedule.Habits.Select(h => h.HabitId));
        Assert.Equal([run], schedule.PreviousCycle!.Habits.Select(h => h.HabitId));
    }

    // Nothing is written to schedules: the revision stays, and the habit's row in the schedule is left as it was
    // (deleted habits are skipped when schedules are read).
    [Fact]
    public async Task Deleting_a_habit_never_writes_to_its_schedules()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var schedule = await WeeklySchedule(client, "2026-11-16", read);

        await DeleteHabit(client, read);

        Assert.Equal(schedule.Revision, Assert.Single(await ListSchedules(client)).Revision);
        Assert.Equal(new[] { new ScheduleHabitRow(read, Removed: false) }, await ScheduleHabitRows(schedule.Id));
    }

    // Its results stay in the database, but GET /api/results no longer returns them.
    [Fact]
    public async Task A_deleted_habits_results_stay_but_are_no_longer_listed()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await WeeklySchedule(client, "2026-11-16", read);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));

        await DeleteHabit(client, read);

        Assert.Empty(await GetResults(client, "2026-11-16", "2026-11-22"));
        await using var db = DatabaseFixture.CreateDbContext();
        var stored = await db.Database.SqlQuery<ResultRow>($"""
            SELECT deleted_at IS NOT NULL AS "Cleared" FROM habits.results WHERE root_habit_id = {read}
            """).ToListAsync(Ct);
        Assert.False(Assert.Single(stored).Cleared);
    }

    // Deleting one habit leaves the others exactly as they were.
    [Fact]
    public async Task Other_habits_are_untouched()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        var run = await CreateHabit(client, "Run");
        await WeeklySchedule(client, "2026-11-16", read, run);
        await Recorded(await PutResult(client, run, Wed18, """{"toggled":true}"""));

        await DeleteHabit(client, read);

        Assert.Equal([run], (await ListHabits(client)).Select(h => h.Id));
        Assert.Equal([run], Assert.Single(await ListSchedules(client)).Habits.Select(h => h.HabitId));
        Assert.Equal([run], (await GetResults(client, "2026-11-16", "2026-11-22")).Select(r => r.HabitId));
    }

    // A new habit with the same name is a different habit: its own id, and none of the old one's results.
    [Fact]
    public async Task A_new_habit_with_the_same_name_starts_fresh()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var old = await CreateHabit(client, "Read");
        await WeeklySchedule(client, "2026-11-16", old);
        await Recorded(await PutResult(client, old, Wed18, """{"toggled":true}"""));
        await DeleteHabit(client, old);

        var fresh = await CreateHabit(client, "Read");

        Assert.NotEqual(old, fresh);
        Assert.Equal([fresh], (await ListHabits(client)).Select(h => h.Id));
        Assert.Empty(await GetResults(client, "2026-11-16", "2026-11-22"));
    }

    // ---- afterwards, and errors ------------------------------------------------------------------
    // A deleted habit is gone: anything that names it is a 404, exactly like a habit that never existed.

    // Read in a weekly schedule from Mon 16, recorded today (Wed 18), then deleted.
    private async Task<(HttpClient Client, Guid Read)> DeletedHabitWithAResult()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        var read = await CreateHabit(client, "Read");
        await WeeklySchedule(client, "2026-11-16", read);
        await Recorded(await PutResult(client, read, Wed18, """{"toggled":true}"""));
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteHabit(client, read)).StatusCode);
        return (client, read);
    }

    [Fact]
    public async Task Recording_a_deleted_habit_is_404()
    {
        var (client, read) = await DeletedHabitWithAResult();

        Assert.Equal(HttpStatusCode.NotFound, (await PutResult(client, read, Wed18, """{"toggled":true}""")).StatusCode);
    }

    [Fact]
    public async Task Clearing_a_deleted_habits_day_is_404()
    {
        var (client, read) = await DeletedHabitWithAResult();

        Assert.Equal(HttpStatusCode.NotFound, (await DeleteResult(client, read, Wed18)).StatusCode);
    }

    [Fact]
    public async Task Editing_a_deleted_habit_is_404()
    {
        var (client, read) = await DeletedHabitWithAResult();

        var response = await PutHabit(client, read, """{"name":"Reading","kind":"toggle"}""");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Already gone: deleting it again is a 404, and nothing changes.
    [Fact]
    public async Task Deleting_a_habit_again_is_404()
    {
        var (client, read) = await DeletedHabitWithAResult();

        Assert.Equal(HttpStatusCode.NotFound, (await DeleteHabit(client, read)).StatusCode);
    }

    // 404, never 403, and their habit stays exactly as it was.
    [Fact]
    public async Task Deleting_someone_elses_habit_is_404_and_leaves_it()
    {
        Today(2026, 11, 18);
        var alice = await NewUser();
        var bob = await NewUser();
        var alices = await CreateHabit(alice, "Alice's");

        var response = await DeleteHabit(bob, alices);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal([alices], (await ListHabits(alice)).Select(h => h.Id));
        Assert.Equal(new[] { false }, await VersionsDeleted(alices));
    }

    [Fact]
    public async Task Deleting_a_habit_that_does_not_exist_is_404()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        Assert.Equal(HttpStatusCode.NotFound, (await DeleteHabit(client, Guid.NewGuid())).StatusCode);
    }

    [Fact]
    public async Task Delete_without_a_token_is_401()
    {
        Today(2026, 11, 18);
        var read = await CreateHabit(await NewUser(), "Read");

        var response = await DeleteHabit(Factory.CreateClient(), read);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(new[] { false }, await VersionsDeleted(read));
    }
}
