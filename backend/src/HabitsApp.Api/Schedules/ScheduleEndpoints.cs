using System.Security.Claims;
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
    // Revision is still "version" in the JSON until PR #41, phase 2.
    public sealed record ScheduleChange(
        Guid? Id,
        [property: JsonPropertyName("version")] int? Revision,
        string? Name,
        DateOnly? Start,
        int? CycleLength,
        bool Deleted = false
    );

    // PUT body: only the schedules that changed.
    public sealed record SaveSchedulesRequest(IReadOnlyList<ScheduleChange>? Schedules);

    public sealed record CycleResponse(
        DateOnly First,
        DateOnly Last
    );

    // What GET and PUT return for each schedule, oldest first.
    public sealed record ScheduleResponse(
        Guid Id,
        [property: JsonPropertyName("version")] int Revision,
        string Name,
        int CycleLength,
        CycleResponse CurrentCycle,
        bool Started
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
            [.. (body.Schedules ?? []).Select(c => new ScheduleService.Change(c.Id, c.Revision, c.Name, c.Start, c.CycleLength, c.Deleted))];
        return (await schedules.SaveAsync(user.UserId(), changes, ct)).ToHttp(list => Results.Ok(ToResponse(list)));
    }

    private static List<ScheduleResponse> ToResponse(List<ScheduleService.CurrentSchedule> schedules) =>
        [.. schedules.Select(s => new ScheduleResponse(s.Id, s.Revision, s.Name, s.CycleLength,
            new CycleResponse(s.CurrentCycle.First, s.CurrentCycle.Last), s.Started))];
}
