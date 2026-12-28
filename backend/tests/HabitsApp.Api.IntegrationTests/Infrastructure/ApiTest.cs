using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using static HabitsApp.Api.IntegrationTests.Endpoints.Habits.HabitsApi;
using static HabitsApp.Api.IntegrationTests.Endpoints.Recording.ResultsApi;
using static HabitsApp.Api.IntegrationTests.Endpoints.Schedules.SchedulesApi;

namespace HabitsApp.Api.IntegrationTests.Infrastructure;

// Shared scaffolding for the endpoint tests: one in-memory app per test class (the class fixture), plus the helpers
// every test needs. Each feature's response shapes and calls live in its own <Feature>Api class
// (Endpoints/Habits/HabitsApi.cs, …), brought in with `using static`.
public abstract class ApiTest(HabitsApiFactory factory) : IClassFixture<HabitsApiFactory>
{
    protected HabitsApiFactory Factory { get; } = factory;

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A signed-in user who has been through first visit (POST /api/me), in New York time.
    protected async Task<HttpClient> NewUser(Guid? userId = null)
    {
        var client = Factory.CreateClientFor(userId ?? Guid.NewGuid());
        var response = await client.PostAsJsonAsync("/api/me", new { timeZone = "America/New_York" }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    // Noon in New York on the given day, so "today" for a New York profile is that day.
    protected void Today(int year, int month, int day) =>
        Factory.Clock.Set(new DateTimeOffset(year, month, day, 17, 0, 0, TimeSpan.Zero));

    // ---- shared scenarios ----

    // Wed 18 Nov 2026, a day in the weekly schedule below.
    protected static readonly DateOnly Wed18 = new(2026, 11, 18);

    // Today Wed 18 Nov, and a new user with the given habits (made by the callback) in a weekly schedule from Mon 16,
    // so today can be recorded.
    protected async Task<HttpClient> UserWithWeeklySchedule(Func<HttpClient, Task<Guid[]>> habits)
    {
        Today(2026, 11, 18);
        var client = await NewUser();
        await CreateSchedule(client, ScheduleWith("Weekly", "2026-11-16", 7, await habits(client)));
        return client;
    }

    // A new user with one toggle in that weekly schedule, recorded today; then the clock moves a minute on, so
    // whatever happens next is later than the result.
    protected async Task<(HttpClient Client, Guid Habit)> RecordedToggle(string name)
    {
        Guid habit = default;
        var client = await UserWithWeeklySchedule(async c => [habit = await CreateHabit(c, name)]);
        await Recorded(await PutResult(client, habit, Wed18, """{"toggled":true}"""));
        Factory.Clock.Advance(TimeSpan.FromMinutes(1));
        return (client, habit);
    }

    // That recorded toggle, then deleted.
    protected async Task<(HttpClient Client, Guid Habit)> DeletedToggle(string name)
    {
        var (client, habit) = await RecordedToggle(name);
        Assert.Equal(HttpStatusCode.NoContent, (await DeleteHabit(client, habit)).StatusCode);
        return (client, habit);
    }

    // A signed-in user whose first visit hasn't happened yet, so there's no profile.
    protected HttpClient UserWithoutProfile() => Factory.CreateClientFor(Guid.NewGuid());

    // Sends a raw JSON body, so a test sends exactly the JSON it means (invalid JSON included).
    public static Task<HttpResponseMessage> SendJson(HttpClient client, HttpMethod method, string url, string json) =>
        client.SendAsync(new HttpRequestMessage(method, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        }, Ct);

    // A 400 whose validation errors name the given field.
    protected static async Task AssertValidationError(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(Ct);
        Assert.Contains(field, problem!.Errors.Keys);
    }

    // A 400 naming the given field (its path in the JSON) as one the API doesn't know.
    protected static async Task AssertUnknownField(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<HttpValidationProblemDetails>(Ct);
        Assert.True(problem!.Errors.TryGetValue(field, out var messages),
            $"Expected an error on {field} but got: {string.Join(", ", problem.Errors.Keys)}");
        Assert.Equal(["Unknown field."], messages);
    }

    // Two JSON values with the same content (key order and number formatting aside).
    protected static void AssertJson(string expected, JsonElement actual) =>
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(expected).RootElement, actual),
            $"Expected {expected} but got {actual.GetRawText()}");

    protected static void AssertJson(string expected, string actual) =>
        AssertJson(expected, JsonDocument.Parse(actual).RootElement);
}
