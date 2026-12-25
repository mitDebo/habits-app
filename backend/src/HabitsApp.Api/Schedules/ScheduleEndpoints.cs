using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using HabitsApp.Api.Auth;
using HabitsApp.Api.Outcomes;
using Microsoft.AspNetCore.Mvc;

namespace HabitsApp.Api.Schedules;

// HTTP only: read the request and the signed-in user, call ScheduleService, turn the outcome into a response.
public static class ScheduleEndpoints
{
    // One schedule in an edit-mode Save. No id: a new schedule. Id + revision: an edit (full new state),
    // or a delete when Deleted is true. Start is the first day of the current cycle after the save.
    // Habits: the schedule's habits in order; left out of an edit, they stay as they are.
    public sealed record ScheduleChange(
        Guid? Id,
        int? Revision,
        string? Name,
        DateOnly? Start,
        int? CycleLength,
        bool Deleted = false,
        IReadOnlyList<ScheduleHabitChange>? Habits = null
    );

    // One habit in a schedule change: its id and removed days (positions in the cycle after the save; none if left out).
    public sealed record ScheduleHabitChange(
        Guid? HabitId,
        IReadOnlyList<int>? RemovedDays
    );

    // PUT body: only the schedules that changed.
    public sealed record SaveSchedulesRequest(IReadOnlyList<ScheduleChange>? Schedules);

    public sealed record CycleResponse(
        DateOnly First,
        DateOnly Last
    );

    // A habit in a schedule: the habit's current name, kind and settings, and its removed days there.
    public sealed record ScheduleHabitResponse(
        Guid HabitId,
        string Name,
        string Kind,
        JsonElement Settings,
        IReadOnlyList<int> RemovedDays
    );

    // The cycle before the current one and the habits it had, for the read-only days before it.
    public sealed record PreviousCycleResponse(
        DateOnly First,
        DateOnly Last,
        IReadOnlyList<ScheduleHabitResponse> Habits
    );

    // What GET and PUT return for each schedule, oldest first. PreviousCycle is left out when there isn't one.
    public sealed record ScheduleResponse(
        Guid Id,
        int Revision,
        string Name,
        int CycleLength,
        CycleResponse CurrentCycle,
        bool Started,
        IReadOnlyList<ScheduleHabitResponse> Habits,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PreviousCycleResponse? PreviousCycle
    );

    // Handler parameters always say where they come from: [FromBody], [FromServices], [FromRoute],
    // [FromQuery]. ClaimsPrincipal and CancellationToken come from the request and take no attribute.
    public static IEndpointRouteBuilder MapScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/schedules", ListSchedules);
        app.MapPut("/api/schedules", SaveSchedules);
        return app;
    }

    // The user's active schedules as they stand today.
    private static async Task<IResult> ListSchedules(
        ClaimsPrincipal user,
        [FromServices] ScheduleService schedules,
        CancellationToken ct) =>
        (await schedules.ListAsync(user.UserId(), ct)).ToHttp(list => Results.Ok(ToResponse(list)));

    // Edit-mode Save. Answers with the full list, exactly like GET.
    private static async Task<IResult> SaveSchedules(
        [FromBody] SaveSchedulesRequest body,
        ClaimsPrincipal user,
        [FromServices] ScheduleService schedules,
        CancellationToken ct)
    {
        List<ScheduleService.Change> changes =
        [
            .. (body.Schedules ?? []).Select(c => new ScheduleService.Change(c.Id, c.Revision, c.Name, c.Start, c.CycleLength,
                c.Deleted, c.Habits?.Select(h => new ScheduleService.HabitChange(h.HabitId, h.RemovedDays)).ToList()))
        ];
        return (await schedules.SaveAsync(user.UserId(), changes, ct)).ToHttp(list => Results.Ok(ToResponse(list)));
    }

    private static List<ScheduleResponse> ToResponse(List<ScheduleService.CurrentSchedule> schedules) =>
        [.. schedules.Select(s => new ScheduleResponse(s.Id, s.Revision, s.Name, s.CycleLength,
            new CycleResponse(s.CurrentCycle.First, s.CurrentCycle.Last), s.Started, ToResponse(s.Habits),
            s.PreviousCycle is { } previous
                ? new PreviousCycleResponse(previous.Cycle.First, previous.Cycle.Last, ToResponse(previous.Habits))
                : null))];

    private static List<ScheduleHabitResponse> ToResponse(IReadOnlyList<ScheduleService.HabitInSchedule> habits) =>
        [.. habits.Select(h => new ScheduleHabitResponse(h.HabitId, h.Name, h.Kind, Json(h.Settings), h.RemovedDays))];

    // Stored settings JSON as a JSON value, so it's sent as an object rather than an escaped string.
    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
