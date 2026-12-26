using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace HabitsApp.Api.IntegrationTests.Infrastructure;

// Shared scaffolding for the endpoint tests: one in-memory app per test class (the class fixture),
// plus the helpers every endpoint needs. Endpoint-specific helpers stay in their own test classes.
public abstract class ApiTest(HabitsApiFactory factory) : IClassFixture<HabitsApiFactory>
{
    protected HabitsApiFactory Factory { get; } = factory;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    // A signed-in user who has been through first visit (POST /api/me), in New York time.
    protected async Task<HttpClient> NewUser(Guid? userId = null)
    {
        var client = Factory.CreateClientFor(userId ?? Guid.NewGuid());
        var response = await client.PostAsJsonAsync("/api/me", new { timeZone = "America/New_York" }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    // A habit for the signed-in user (a toggle unless told otherwise; settings as JSON); returns its id.
    protected static async Task<Guid> CreateHabit(HttpClient client, string name, string kind = "toggle", string? settings = null)
    {
        var json = settings is null
            ? $$"""{"name":"{{name}}","kind":"{{kind}}"}"""
            : $$"""{"name":"{{name}}","kind":"{{kind}}","settings":{{settings}}}""";
        var response = await SendJson(client, HttpMethod.Post, "/api/habits", json);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CreatedHabit>(Ct))!.Id;
    }

    private sealed record CreatedHabit(Guid Id);

    // A signed-in user whose first visit hasn't happened yet, so there's no profile.
    protected HttpClient UserWithoutProfile() => Factory.CreateClientFor(Guid.NewGuid());

    // Sends a raw JSON body, so a test sends exactly the JSON it means (invalid JSON included).
    protected static Task<HttpResponseMessage> SendJson(HttpClient client, HttpMethod method, string url, string json) =>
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
}
