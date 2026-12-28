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
}
