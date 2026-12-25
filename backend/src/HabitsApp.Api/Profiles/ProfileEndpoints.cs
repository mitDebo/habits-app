using System.Security.Claims;
using HabitsApp.Api.Auth;
using HabitsApp.Api.Outcomes;
using Microsoft.AspNetCore.Mvc;

namespace HabitsApp.Api.Profiles;

// HTTP only: read the request and the signed-in user, call ProfileService, turn the outcome into a response.
public static class ProfileEndpoints
{
    // POST body: the browser's time zone, used only if the profile doesn't exist yet.
    public sealed record EnsureProfileRequest(string? TimeZone);

    // PATCH body: any subset of the settings; a missing (or null) field is left as it is.
    public sealed record UpdateProfileRequest(
        string? TimeZone,
        string? WeekStart,
        string? DateFormat,
        string? ShortDateFormat
    );

    // What both endpoints return: the whole profile plus "today" in its time zone.
    public sealed record ProfileResponse(
        string TimeZone,
        string WeekStart,
        string DateFormat,
        string ShortDateFormat,
        DateOnly Today
    );

    // Handler parameters always say where they come from: [FromBody], [FromServices], [FromRoute],
    // [FromQuery]. ClaimsPrincipal (HttpContext.User) and CancellationToken (HttpContext.RequestAborted)
    // are filled from the current request and take no attribute.
    public static IEndpointRouteBuilder MapProfileEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/me", EnsureProfile);
        app.MapPatch("/api/me", UpdateProfile);
        return app;
    }

    // First visit: create the profile if it's missing, then return it. 200 either way.
    private static async Task<IResult> EnsureProfile(
        [FromBody] EnsureProfileRequest body,
        ClaimsPrincipal user,
        [FromServices] ProfileService profiles,
        CancellationToken ct) =>
        (await profiles.EnsureAsync(user.UserId(), body.TimeZone, ct))
            .ToHttp(profile => Results.Ok(ToResponse(profile)));

    // Settings: change only the fields sent.
    private static async Task<IResult> UpdateProfile(
        [FromBody] UpdateProfileRequest body,
        ClaimsPrincipal user,
        [FromServices] ProfileService profiles,
        CancellationToken ct) =>
        (await profiles.UpdateAsync(user.UserId(),
            new ProfileService.SettingsChange(body.TimeZone, body.WeekStart, body.DateFormat, body.ShortDateFormat), ct))
            .ToHttp(profile => Results.Ok(ToResponse(profile)));

    private static ProfileResponse ToResponse(ProfileService.ProfileSnapshot profile) =>
        new(profile.TimeZone, profile.WeekStart, profile.DateFormat, profile.ShortDateFormat, profile.Today);
}
