using System.Security.Claims;
using System.Text.Json;
using HabitsApp.Api.Auth;
using HabitsApp.Api.Outcomes;
using Microsoft.AspNetCore.Mvc;

namespace HabitsApp.Api.Habits;

// HTTP only: read the request and the signed-in user, call HabitService, turn the outcome into a response.
public static class HabitEndpoints
{
    // POST and PUT body: the habit's full state. Settings stay raw JSON until the kind is known, so a bad kind is a
    // clean 400 on "kind".
    public sealed record HabitRequest(
        string? Name,
        string? Kind,
        JsonElement? Settings
    );

    // What every habit endpoint returns. Id is the habit's lasting identity (its root id).
    // Schedules: the active schedules it's in (their ids), in the schedules' order; none for a new habit.
    public sealed record HabitResponse(
        Guid Id,
        string Kind,
        string Name,
        JsonElement Settings,
        IReadOnlyList<Guid> Schedules
    );

    // Handler parameters always say where they come from: [FromBody], [FromServices], [FromRoute],
    // [FromQuery]. ClaimsPrincipal and CancellationToken come from the request and take no attribute.
    public static IEndpointRouteBuilder MapHabitEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/habits", CreateHabit);
        app.MapGet("/api/habits", ListHabits);
        app.MapGet("/api/habits/{habitId:guid}", GetHabit);
        app.MapPut("/api/habits/{habitId:guid}", UpdateHabit);
        app.MapDelete("/api/habits/{habitId:guid}", DeleteHabit);
        return app;
    }

    // Create a habit. 201 with the habit.
    private static async Task<IResult> CreateHabit(
        [FromBody] HabitRequest body,
        ClaimsPrincipal user,
        [FromServices] HabitService habits,
        CancellationToken ct) =>
        (await habits.CreateAsync(user.UserId(), new HabitService.HabitState(body.Name, body.Kind, body.Settings), ct))
            .ToHttp(habit => Results.Created($"/api/habits/{habit.RootId}", ToResponse(habit, [])));

    // The user's current habits, oldest first.
    private static async Task<IResult> ListHabits(
        ClaimsPrincipal user,
        [FromServices] HabitService habits,
        CancellationToken ct) =>
        Results.Ok((await habits.ListAsync(user.UserId(), ct)).Select(h => ToResponse(h.Habit, h.Schedules)).ToList());

    // One habit by its id (the root id). 404 when it isn't the caller's, doesn't exist or was deleted.
    private static async Task<IResult> GetHabit(
        [FromRoute] Guid habitId,
        ClaimsPrincipal user,
        [FromServices] HabitService habits,
        CancellationToken ct) =>
        (await habits.GetAsync(user.UserId(), habitId, ct)).ToHttp(h => Results.Ok(ToResponse(h.Habit, h.Schedules)));

    // Edit a habit: the full new state. 200 with the habit (its id stays the root id, even after a new version).
    private static async Task<IResult> UpdateHabit(
        [FromRoute] Guid habitId,
        [FromBody] HabitRequest body,
        ClaimsPrincipal user,
        [FromServices] HabitService habits,
        CancellationToken ct) =>
        (await habits.UpdateAsync(user.UserId(), habitId, new HabitService.HabitState(body.Name, body.Kind, body.Settings), ct))
            .ToHttp(h => Results.Ok(ToResponse(h.Habit, h.Schedules)));

    // Delete a habit (by its root id). 204; 404 when it isn't the caller's, doesn't exist or was already deleted.
    private static async Task<IResult> DeleteHabit(
        [FromRoute] Guid habitId,
        ClaimsPrincipal user,
        [FromServices] HabitService habits,
        CancellationToken ct) =>
        (await habits.DeleteAsync(user.UserId(), habitId, ct)).ToHttp(_ => Results.NoContent());

    private static HabitResponse ToResponse(Habit habit, IReadOnlyList<Guid> schedules)
    {
        using var settings = JsonDocument.Parse(habit.Settings);
        return new HabitResponse(habit.RootId, habit.Kind, habit.Name, settings.RootElement.Clone(), schedules);
    }
}
