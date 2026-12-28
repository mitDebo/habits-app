using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Recording;

// The recording API as the tests use it: the response shape and the calls. Shared by every test class that records
// results (bring it in with `using static`).
public static class ResultsApi
{
    // PUT's result and GET's items: { "habitId", "date", "value" }.
    public sealed record ResultBody(
        Guid HabitId,
        DateOnly Date,
        JsonElement Value
    );

    public static Task<HttpResponseMessage> PutResult(HttpClient client, Guid habitId, DateOnly date, string value) =>
        ApiTest.SendJson(client, HttpMethod.Put, $"/api/results/{habitId}/{date:yyyy-MM-dd}", value);

    public static Task<HttpResponseMessage> DeleteResult(HttpClient client, Guid habitId, DateOnly date) =>
        client.DeleteAsync($"/api/results/{habitId}/{date:yyyy-MM-dd}", ApiTest.Ct);

    // A 200 from PUT, and the result it stored.
    public static async Task<ResultBody> Recorded(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ResultBody>(ApiTest.Ct))!;
    }

    public static async Task<List<ResultBody>> GetResults(HttpClient client, string from, string to)
    {
        var response = await client.GetAsync($"/api/results?from={from}&to={to}", ApiTest.Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<ResultBody>>(ApiTest.Ct))!;
    }
}
