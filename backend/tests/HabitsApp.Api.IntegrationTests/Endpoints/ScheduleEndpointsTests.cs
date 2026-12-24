using System.Net;
using System.Net.Http.Json;
using System.Text;
using HabitsApp.Api.IntegrationTests.Infrastructure;

namespace HabitsApp.Api.IntegrationTests.Endpoints;

// Spec: v1-test-scenarios / slice 3 — schedules: tabs, start & length.
// GET returns active schedules, oldest first:
//   { "id", "version", "name", "cycleLength", "currentCycle": { "first", "last" }, "started" }
// PUT (edit-mode Save) sends only the changed schedules:
//   { "schedules": [ { "name", "start", "cycleLength" },                      ← new tab
//                    { "id", "version", "name", "start", "cycleLength" },     ← edit
//                    { "id", "version", "deleted": true } ] }                 ← delete
// and answers with the full list, exactly like GET. "Today" is the profile's (America/New_York).
public class ScheduleEndpointsTests(HabitsApiFactory factory) : IClassFixture<HabitsApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record CycleBody(DateOnly First, DateOnly Last);

    private sealed record ScheduleBody(
        Guid Id, int Version, string Name, int CycleLength, CycleBody CurrentCycle, bool Started);

    // Noon in New York on the given day, so "today" for the profile is that day.
    private void Today(int year, int month, int day) =>
        factory.Clock.Set(new DateTimeOffset(year, month, day, 17, 0, 0, TimeSpan.Zero));

    // A signed-in user who has been through first visit (POST /api/me).
    private async Task<HttpClient> NewUser()
    {
        var client = factory.CreateClientFor(Guid.NewGuid());
        var response = await client.PostAsJsonAsync("/api/me", new { timeZone = "America/New_York" }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    private static Task<HttpResponseMessage> PutSchedules(HttpClient client, string json) =>
        client.PutAsync("/api/schedules", new StringContent(json, Encoding.UTF8, "application/json"), Ct);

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

    private static string NewTab(string name, string start, int cycleLength) =>
        $$"""{"schedules":[{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}}}]}""";

    // ---- GET /api/schedules ----------------------------------------------------------------

    [Fact]
    public async Task A_new_user_has_no_schedules()
    {
        var client = await NewUser();

        Assert.Empty(await ListSchedules(client));
    }

    // ---- PUT /api/schedules: creating tabs -------------------------------------------------

    [Fact]
    public async Task A_new_tab_is_created_and_then_listed()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewTab("Schedule 1", "2026-11-16", 7))));

        Assert.NotEqual(Guid.Empty, saved.Id);
        Assert.Equal(1, saved.Version);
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

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewTab("Weekly", "2026-11-02", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 16), new(2026, 11, 22)), saved.CurrentCycle);
        Assert.True(saved.Started);
    }

    // 9 days, anchored Thu 4 Jun, asked Sat 13 Jun → the cycle Sat 13 – Sun 21.
    [Fact]
    public async Task A_nine_day_schedule_shows_the_cycle_containing_today()
    {
        Today(2026, 6, 13);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewTab("Nine", "2026-06-04", 9))));

        Assert.Equal(new CycleBody(new(2026, 6, 13), new(2026, 6, 21)), saved.CurrentCycle);
    }

    [Fact]
    public async Task A_future_schedule_shows_its_first_cycle_and_has_not_started()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewTab("Later", "2026-11-30", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 30), new(2026, 12, 6)), saved.CurrentCycle);
        Assert.False(saved.Started);
    }

    // The first day counts as started (today in the profile's time zone, not UTC).
    [Fact]
    public async Task A_schedule_starting_today_has_started()
    {
        Today(2026, 11, 18);
        var client = await NewUser();

        var saved = Assert.Single(await Saved(await PutSchedules(client, NewTab("Today", "2026-11-18", 7))));

        Assert.Equal(new CycleBody(new(2026, 11, 18), new(2026, 11, 24)), saved.CurrentCycle);
        Assert.True(saved.Started);
    }

    [Fact]
    public async Task Tabs_are_listed_oldest_first()
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        foreach (var name in new[] { "First", "Second", "Third" })
        {
            await Saved(await PutSchedules(client, NewTab(name, "2026-11-16", 7)));
            factory.Clock.Advance(TimeSpan.FromMinutes(1));
        }

        var names = (await ListSchedules(client)).Select(s => s.Name);

        Assert.Equal(["First", "Second", "Third"], names);
    }

    [Fact]
    public async Task Several_new_tabs_in_one_save_keep_the_order_sent()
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
        await Saved(await PutSchedules(alice, NewTab("Alice's", "2026-11-16", 7)));

        await Saved(await PutSchedules(bob, NewTab("Bob's", "2026-11-16", 7)));

        Assert.Equal(["Alice's"], (await ListSchedules(alice)).Select(s => s.Name));
        Assert.Equal(["Bob's"], (await ListSchedules(bob)).Select(s => s.Name));
    }

    [Fact]
    public async Task Get_without_a_token_is_401()
    {
        var response = await factory.CreateClient().GetAsync("/api/schedules", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Put_without_a_token_is_401()
    {
        var response = await PutSchedules(factory.CreateClient(), NewTab("Schedule 1", "2026-11-16", 7));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // "Today" needs the profile's time zone, so there's nothing to show before first visit.
    [Fact]
    public async Task Get_before_the_profile_exists_is_404()
    {
        var client = factory.CreateClientFor(Guid.NewGuid());

        var response = await client.GetAsync("/api/schedules", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Put_before_the_profile_exists_is_404()
    {
        var client = factory.CreateClientFor(Guid.NewGuid());

        var response = await PutSchedules(client, NewTab("Schedule 1", "2026-11-16", 7));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
