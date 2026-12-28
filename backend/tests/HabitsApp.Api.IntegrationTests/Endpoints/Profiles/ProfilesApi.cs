using System.Net;
using System.Net.Http.Json;
using HabitsApp.Api.IntegrationTests.Infrastructure;

namespace HabitsApp.Api.IntegrationTests.Endpoints.Profiles;

// The profile API as the tests use it: the response shape and the calls (bring it in with `using static`).
public static class ProfilesApi
{
    // POST and PATCH /api/me's profile, plus "today" in its time zone.
    public sealed record ProfileBody(
        string TimeZone,
        string WeekStart,
        string DateFormat,
        string ShortDateFormat,
        DateOnly Today
    );

    public static Task<HttpResponseMessage> PostMe(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/me", body, ApiTest.Ct);

    public static Task<HttpResponseMessage> PatchMe(HttpClient client, string json) =>
        ApiTest.SendJson(client, HttpMethod.Patch, "/api/me", json);

    // A 200, and the profile it answered with.
    public static async Task<ProfileBody> ReadProfile(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ProfileBody>(ApiTest.Ct))!;
    }
}
