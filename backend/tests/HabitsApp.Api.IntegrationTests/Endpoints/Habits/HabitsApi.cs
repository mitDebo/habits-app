using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Habits;

// The habits API as the tests use it: the response shape and the calls. Shared by every test class that needs
// habits (bring it in with `using static`).
public static class HabitsApi
{
    // GET, POST and PUT's habit: { "id", "kind", "name", "settings", "schedules" }.
    public sealed record HabitBody(
        Guid Id,
        string Kind,
        string Name,
        JsonElement Settings,
        List<Guid> Schedules
    );

    private sealed record CreatedHabit(Guid Id);

    public static Task<HttpResponseMessage> PostHabit(HttpClient client, string json) =>
        ApiTest.SendJson(client, HttpMethod.Post, "/api/habits", json);

    public static Task<HttpResponseMessage> GetHabit(HttpClient client, Guid habitId) =>
        client.GetAsync($"/api/habits/{habitId}", ApiTest.Ct);

    public static Task<HttpResponseMessage> PutHabit(HttpClient client, Guid habitId, string json) =>
        ApiTest.SendJson(client, HttpMethod.Put, $"/api/habits/{habitId}", json);

    public static Task<HttpResponseMessage> DeleteHabit(HttpClient client, Guid habitId) =>
        client.DeleteAsync($"/api/habits/{habitId}", ApiTest.Ct);

    // A 201 from POST, and the habit it created.
    public static async Task<HabitBody> Created(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HabitBody>(ApiTest.Ct))!;
    }

    // A 200 from GET or PUT, and the habit it answered with.
    public static async Task<HabitBody> ReadHabit(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<HabitBody>(ApiTest.Ct))!;
    }

    public static async Task<List<HabitBody>> ListHabits(HttpClient client)
    {
        var response = await client.GetAsync("/api/habits", ApiTest.Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<HabitBody>>(ApiTest.Ct))!;
    }

    // A habit's state for POST or PUT: { "name", "kind", "settings" } (settings as JSON; left out when null).
    public static string HabitJson(string name, string kind = "toggle", string? settings = null) =>
        settings is null
            ? $$"""{"name":"{{name}}","kind":"{{kind}}"}"""
            : $$"""{"name":"{{name}}","kind":"{{kind}}","settings":{{settings}}}""";

    // A habit for the signed-in user (a toggle unless told otherwise; settings as JSON); returns its id.
    public static async Task<Guid> CreateHabit(HttpClient client, string name, string kind = "toggle", string? settings = null)
    {
        var response = await PostHabit(client, HabitJson(name, kind, settings));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedHabit>(ApiTest.Ct))!.Id;
    }
}
