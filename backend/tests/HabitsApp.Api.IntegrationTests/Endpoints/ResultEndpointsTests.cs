using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.IntegrationTests.Endpoints;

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

    private sealed record CreatedHabit(Guid Id);

    private static readonly DateOnly Wed18 = new(2026, 11, 18);

    // A habit of any kind for the signed-in user; returns its id.
    private static async Task<Guid> CreateHabit(HttpClient client, string name, string kind, string settings)
    {
        var response = await SendJson(client, HttpMethod.Post, "/api/habits",
            $$"""{"name":"{{name}}","kind":"{{kind}}","settings":{{settings}}}""");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedHabit>(Ct))!.Id;
    }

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
}
