using System.Security.Claims;
using System.Text.Json;
using HabitsApp.Api.Auth;
using HabitsApp.Api.Outcomes;
using Microsoft.AspNetCore.Mvc;

namespace HabitsApp.Api.Recording;

// HTTP only: read the request and the signed-in user, call ResultService, turn the outcome into a response.
public static class ResultEndpoints
{
    // What PUT returns and GET lists: a habit's value on a day.
    public sealed record ResultResponse(
        Guid HabitId,
        DateOnly Date,
        JsonElement Value
    );

    // Handler parameters always say where they come from: [FromBody], [FromServices], [FromRoute],
    // [FromQuery]. ClaimsPrincipal and CancellationToken come from the request and take no attribute.
    public static IEndpointRouteBuilder MapResultEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/results", ListResults);
        app.MapPut("/api/results/{habitId:guid}/{date}", RecordResult);
        app.MapDelete("/api/results/{habitId:guid}/{date}", ClearResult);
        return app;
    }

    // The caller's results from one day to another (both included).
    private static async Task<IResult> ListResults(
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        ClaimsPrincipal user,
        [FromServices] ResultService results,
        CancellationToken ct) =>
        (await results.ListAsync(user.UserId(), from, to, ct)).ToHttp(list => Results.Ok(list.Select(ToResponse).ToList()));

    // Record a day: the body is the value. 200 with the stored result.
    private static async Task<IResult> RecordResult(
        [FromRoute] Guid habitId,
        [FromRoute] DateOnly date,
        [FromBody] JsonElement value,
        ClaimsPrincipal user,
        [FromServices] ResultService results,
        CancellationToken ct) =>
        (await results.RecordAsync(user.UserId(), habitId, date, value, ct)).ToHttp(result => Results.Ok(ToResponse(result)));

    // Clear a day. 204, also when it was already empty.
    private static async Task<IResult> ClearResult(
        [FromRoute] Guid habitId,
        [FromRoute] DateOnly date,
        ClaimsPrincipal user,
        [FromServices] ResultService results,
        CancellationToken ct) =>
        (await results.ClearAsync(user.UserId(), habitId, date, ct)).ToHttp(_ => Results.NoContent());

    private static ResultResponse ToResponse(Result result)
    {
        using var value = JsonDocument.Parse(result.Value);
        return new ResultResponse(result.RootHabitId, result.Date, value.RootElement.Clone());
    }
}
