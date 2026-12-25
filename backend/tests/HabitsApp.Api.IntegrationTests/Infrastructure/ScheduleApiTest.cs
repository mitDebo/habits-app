namespace HabitsApp.Api.IntegrationTests.Infrastructure;

// Helpers shared by the schedule test classes (slice 3's ScheduleEndpointsTests and slice 4's ScheduleHabitsTests).
// Each class keeps its own response records, since slice 4's responses carry more.
public abstract class ScheduleApiTest(HabitsApiFactory factory) : ApiTest(factory)
{
    // Noon in New York on the given day, so "today" for the profile is that day.
    protected void Today(int year, int month, int day) =>
        Factory.Clock.Set(new DateTimeOffset(year, month, day, 17, 0, 0, TimeSpan.Zero));

    protected static Task<HttpResponseMessage> PutSchedules(HttpClient client, string json) =>
        SendJson(client, HttpMethod.Put, "/api/schedules", json);

    protected static string NewSchedule(string name, string start, int cycleLength) =>
        $$"""{"schedules":[{"name":"{{name}}","start":"{{start}}","cycleLength":{{cycleLength}}}]}""";

    protected static string Save(params string[] items) => $$"""{"schedules":[{{string.Join(",", items)}}]}""";
}
