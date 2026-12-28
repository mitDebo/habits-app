using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Schedules;

// The schedules API as the tests use it: the response shapes and the calls. Shared by every test class that needs
// schedules (bring it in with `using static`).
public static class SchedulesApi
{
    public sealed record CycleBody(
        DateOnly First,
        DateOnly Last
    );

    // A habit as a schedule shows it.
    public sealed record ScheduleHabitBody(
        Guid HabitId,
        string Name,
        string Kind,
        JsonElement Settings,
        List<int> RemovedDays
    );

    public sealed record PreviousCycleBody(
        DateOnly First,
        DateOnly Last,
        List<ScheduleHabitBody> Habits
    );

    // GET and PUT's schedule. PreviousCycle is null when the response leaves it out.
    // Lists inside make two of these unequal by Assert.Equal (lists compare by reference): use Assert.Equivalent.
    public sealed record ScheduleBody(
        Guid Id,
        int Revision,
        string Name,
        int CycleLength,
        CycleBody CurrentCycle,
        bool Started,
        List<ScheduleHabitBody> Habits,
        PreviousCycleBody? PreviousCycle
    );

    public static Task<HttpResponseMessage> PutSchedules(HttpClient client, string json) =>
        ApiTest.SendJson(client, HttpMethod.Put, "/api/schedules", json);

    // A 200 from PUT, and the full list it answered with.
    public static async Task<List<ScheduleBody>> Saved(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ScheduleBody>>(ApiTest.Ct))!;
    }

    public static async Task<List<ScheduleBody>> ListSchedules(HttpClient client)
    {
        var response = await client.GetAsync("/api/schedules", ApiTest.Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ScheduleBody>>(ApiTest.Ct))!;
    }

    // A save holding one new schedule, without habits.
    public static string NewSchedule(string name, string start, int cycleLength) =>
        $$"""{"schedules":[{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}}}]}""";

    // A save holding the given schedule items (each a JSON object).
    public static string Save(params string[] items) => $$"""{"schedules":[{{string.Join(",", items)}}]}""";

    // Saves one new schedule and returns it as saved.
    public static async Task<ScheduleBody> CreateSchedule(HttpClient client, string item) =>
        Assert.Single(await Saved(await PutSchedules(client, Save(item))));

    // ---- schedule items for a save ----

    // One habit in a schedule item: its id and its removed days (none if not given).
    public static string HabitItem(Guid habitId, params int[] removedDays) =>
        $$"""{"habitId":"{{habitId}}","removedDays":[{{string.Join(",", removedDays)}}]}""";

    // A schedule item's "habits" list.
    public static string HabitItems(params string[] items) => $"[{string.Join(",", items)}]";

    // A new schedule item; habits is a "habits" list, or null to leave it out (no habits).
    public static string NewItem(string name, string start, int cycleLength, string? habits = null) =>
        habits is null
            ? $$"""{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}}}"""
            : $$"""{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}},"habits":{{habits}}}""";

    // A new schedule item holding these habits, in order, with no removed days.
    public static string ScheduleWith(string name, string start, int cycleLength, params Guid[] habits) =>
        NewItem(name, start, cycleLength, HabitItems([.. habits.Select(h => HabitItem(h))]));

    // An edit of a schedule as it stands, with any of its name, start (its current cycle's first day) and cycle length
    // changed. habits is a "habits" list, or null to leave "habits" out (so they stay as they are).
    public static string EditItem(
        ScheduleBody schedule, string? name = null, string? start = null, int? cycleLength = null, string? habits = null)
    {
        var item = $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"name":"{{name ?? schedule.Name}}","start":"{{start ?? schedule.CurrentCycle.First.ToString("yyyy-MM-dd")}}","cycleLength":{{cycleLength ?? schedule.CycleLength}}""";
        return habits is null ? item + "}" : item + $$""","habits":{{habits}}}""";
    }

    // A delete of a schedule as it stands.
    public static string DeleteItem(ScheduleBody schedule) =>
        $$"""{"id":"{{schedule.Id}}","revision":{{schedule.Revision}},"deleted":true}""";
}
