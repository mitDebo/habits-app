using System.Security.Claims;
using HabitsApp.Api.Auth;
using HabitsApp.Api.Data;
using HabitsApp.Api.Profiles;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.Schedules;

public static class ScheduleEndpoints
{
    // One schedule in an edit-mode Save. No id: a new schedule. Id + version: an edit (full new state),
    // or a delete when Deleted is true. Start is the first day of the current cycle after the save.
    public sealed record ScheduleChange(
        Guid? Id, int? Version, string? Name, DateOnly? Start, int? CycleLength, bool Deleted = false);

    // PUT body: only the schedules that changed.
    public sealed record SaveSchedulesRequest(IReadOnlyList<ScheduleChange>? Schedules);

    public sealed record CycleResponse(DateOnly First, DateOnly Last);

    // What GET and PUT return for each schedule, oldest first.
    public sealed record ScheduleResponse(
        Guid Id, int Version, string Name, int CycleLength, CycleResponse CurrentCycle, bool Started);

    // Handler parameters always say where they come from: [FromBody], [FromServices], [FromRoute],
    // [FromQuery]. ClaimsPrincipal and CancellationToken come from the request and take no attribute.
    public static IEndpointRouteBuilder MapScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/schedules", ListSchedules);
        app.MapPut("/api/schedules", SaveSchedules);
        return app;
    }

    // The user's active schedules as they stand today (in the profile's time zone).
    private static async Task<IResult> ListSchedules(
        ClaimsPrincipal user,
        [FromServices] HabitsDbContext db,
        [FromServices] TimeProvider clock,
        CancellationToken ct)
    {
        var profile = await db.Profiles.FindAsync([user.UserId()], ct);
        if (profile is null)
            return Results.NotFound();

        return Results.Ok(await Current(db, profile, clock, ct));
    }

    // Edit-mode Save. Answers with the full list, exactly like GET.
    private static async Task<IResult> SaveSchedules(
        [FromBody] SaveSchedulesRequest body,
        ClaimsPrincipal user,
        [FromServices] HabitsDbContext db,
        [FromServices] TimeProvider clock,
        CancellationToken ct)
    {
        var profile = await db.Profiles.FindAsync([user.UserId()], ct);
        if (profile is null)
            return Results.NotFound();

        var changes = body.Schedules ?? [];

        // Edits and deletes arrive in chunks I5 and I6.
        if (changes.Any(c => c.Id is not null))
            return Results.StatusCode(StatusCodes.Status501NotImplemented);

        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < changes.Count; i++)
            ValidateNew(changes[i], $"schedules[{i}]", errors);
        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var now = clock.GetUtcNow();
        var lastPosition = await db.Schedules
            .Where(s => s.UserId == profile.UserId)
            .MaxAsync(s => (short?)s.Position, ct) ?? (short)0;

        foreach (var change in changes)
        {
            var schedule = new Schedule
            {
                Id = Guid.CreateVersion7(),
                UserId = profile.UserId,
                Version = 1,
                Position = ++lastPosition,
                CreatedAt = now,
            };
            db.Schedules.Add(schedule);
            db.ScheduleVersions.Add(new ScheduleVersion
            {
                Id = Guid.CreateVersion7(),
                ScheduleId = schedule.Id,
                Name = change.Name!.Trim(),
                EffectiveFrom = change.Start!.Value,
                CycleLengthDays = (short)change.CycleLength!.Value,
                CreatedAt = now,
            });
        }
        await db.SaveChangesAsync(ct);

        return Results.Ok(await Current(db, profile, clock, ct));
    }

    // A new schedule needs a valid name, a start and a valid cycle length. Errors are keyed by its place
    // in the request ("schedules[1].name").
    private static void ValidateNew(ScheduleChange change, string prefix, Dictionary<string, string[]> errors)
    {
        foreach (var (field, messages) in ScheduleRules.ValidateName(change.Name?.Trim()))
            errors[$"{prefix}.{field}"] = messages;

        if (change.Start is null)
            errors[$"{prefix}.start"] = ["A start date is required."];

        if (change.CycleLength is not { } length)
            errors[$"{prefix}.cycleLength"] = ["A cycle length is required."];
        else
            foreach (var (field, messages) in ScheduleRules.ValidateCycleLength(length))
                errors[$"{prefix}.{field}"] = messages;
    }

    // Every active schedule as it stands today, oldest first.
    private static async Task<List<ScheduleResponse>> Current(
        HabitsDbContext db, Profile profile, TimeProvider clock, CancellationToken ct)
    {
        var today = ProfileRules.Today(clock.GetUtcNow(), profile.TimeZone);

        var schedules = await db.Schedules
            .Where(s => s.UserId == profile.UserId)
            .OrderBy(s => s.Position)
            .ToListAsync(ct);
        var ids = schedules.Select(s => s.Id).ToList();
        var versions = (await db.ScheduleVersions.Where(v => ids.Contains(v.ScheduleId)).ToListAsync(ct))
            .ToLookup(v => v.ScheduleId);

        return [.. schedules.Select(s => ToResponse(s, [.. versions[s.Id]], today))];
    }

    // What a schedule shows today. Normally the version in effect and the cycle containing today. If a version
    // starts after today (a schedule that hasn't started, or a start moved past today), the tab shows that
    // upcoming version's first cycle instead, as not started; the days before it stay with the old version.
    private static ScheduleResponse ToResponse(Schedule schedule, List<ScheduleVersion> versions, DateOnly today)
    {
        var upcoming = versions.Where(v => v.EffectiveFrom > today).MinBy(v => v.EffectiveFrom);
        if (upcoming is not null)
        {
            var first = ScheduleCycles.CycleOn(upcoming.Setup, upcoming.EffectiveFrom);
            return Response(schedule, upcoming, first, started: false);
        }

        var resolved = ScheduleCycles.Resolve([.. versions.Select(v => v.Setup)], today);
        var current = versions.Single(v => v.EffectiveFrom == resolved.Version.EffectiveFrom);
        return Response(schedule, current, resolved.Cycle, started: true);
    }

    private static ScheduleResponse Response(Schedule schedule, ScheduleVersion version, Cycle cycle, bool started) =>
        new(schedule.Id, schedule.Version, version.Name, version.CycleLengthDays,
            new CycleResponse(cycle.First, cycle.Last), started);
}
