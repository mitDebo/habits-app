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
        var lastPosition = await db.Schedules
            .Where(s => s.UserId == profile.UserId)
            .MaxAsync(s => (short?)s.Position, ct) ?? (short)0;
        var now = clock.GetUtcNow();
        var ids = changes.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToList();
        var existing = await db.Schedules
            .Where(s => s.UserId == profile.UserId && ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);
        var existingVersions = (await db.ScheduleVersions.Where(v => ids.Contains(v.ScheduleId)).ToListAsync(ct))
            .ToLookup(v => v.ScheduleId);
        var save = new PendingSave(db, profile.UserId, now, ProfileRules.Today(now, profile.TimeZone), lastPosition,
            existing, existingVersions);

        // Each change is checked and staged by its own kind. Nothing is written until every change is valid.
        for (var i = 0; i < changes.Count; i++)
        {
            var change = changes[i];
            var prefix = $"schedules[{i}]";
            switch (KindOf(change))
            {
                case ChangeKind.New:
                    AddSchedule(save, change, prefix);
                    break;
                case ChangeKind.Edit:
                    EditSchedule(save, change, prefix);
                    break;
                case ChangeKind.Delete:
                    DeleteSchedule(save, change, prefix);
                    break;
            }
        }

        if (save.Errors.Count > 0)
            return Results.ValidationProblem(save.Errors);

        await db.SaveChangesAsync(ct);
        return Results.Ok(await Current(db, profile, clock, ct));
    }

    private enum ChangeKind { New, Edit, Delete }

    // No id: a new schedule. An id with "deleted": a delete. Any other id: an edit.
    private static ChangeKind KindOf(ScheduleChange change) =>
        change.Id is null ? ChangeKind.New
        : change.Deleted ? ChangeKind.Delete
        : ChangeKind.Edit;

    // What one Save is building up: the changes staged so far and any errors, keyed "schedules[i].field".
    private sealed class PendingSave(
        HabitsDbContext db,
        Guid userId,
        DateTimeOffset now,
        DateOnly today,
        short lastPosition,
        IReadOnlyDictionary<Guid, Schedule> schedules,
        ILookup<Guid, ScheduleVersion> versions)
    {
        public HabitsDbContext Db { get; } = db;
        public Guid UserId { get; } = userId;
        public DateTimeOffset Now { get; } = now;
        public DateOnly Today { get; } = today;

        // The user's schedules named in the request, with their versions, loaded up front.
        public IReadOnlyDictionary<Guid, Schedule> Schedules { get; } = schedules;
        public List<ScheduleVersion> VersionsOf(Guid scheduleId) => [.. versions[scheduleId]];
        public Dictionary<string, string[]> Errors { get; } = new();

        // New schedules go after the highest active position, in the order sent.
        public short NextPosition() => ++lastPosition;

        public void AddErrors(string prefix, IReadOnlyDictionary<string, string[]> errors)
        {
            foreach (var (field, messages) in errors)
                Errors[$"{prefix}.{field}"] = messages;
        }
    }

    // The full state sent for a new or edited schedule: a valid name, a start and a valid cycle length.
    // False (with errors recorded) when anything is missing or invalid.
    private static bool ValidateState(PendingSave save, ScheduleChange change, string? name, string prefix)
    {
        var errorsBefore = save.Errors.Count;
        save.AddErrors(prefix, ScheduleRules.ValidateName(name));
        if (change.Start is null)
            save.Errors[$"{prefix}.start"] = ["A start date is required."];
        if (change.CycleLength is not { } length)
            save.Errors[$"{prefix}.cycleLength"] = ["A cycle length is required."];
        else
            save.AddErrors(prefix, ScheduleRules.ValidateCycleLength(length));
        return save.Errors.Count == errorsBefore;
    }

    // A new schedule: version 1, the next position, and its first version from the given start.
    private static void AddSchedule(PendingSave save, ScheduleChange change, string prefix)
    {
        var name = change.Name?.Trim();
        if (!ValidateState(save, change, name, prefix))
            return;

        var schedule = new Schedule
        {
            Id = Guid.CreateVersion7(),
            UserId = save.UserId,
            Version = 1,
            Position = save.NextPosition(),
            CreatedAt = save.Now,
        };
        save.Db.Schedules.Add(schedule);
        save.Db.ScheduleVersions.Add(new ScheduleVersion
        {
            Id = Guid.CreateVersion7(),
            ScheduleId = schedule.Id,
            Name = name!,
            EffectiveFrom = change.Start!.Value,
            CycleLengthDays = (short)change.CycleLength!.Value,
            CreatedAt = save.Now,
        });
    }

    // An edit sends the schedule's full new state; Start is the current cycle's first day after the edit.
    // - Not started yet, or a start already moved past today: that upcoming version changes in place.
    // - This cycle already has its own version: that version changes in place (one version per cycle).
    // - Otherwise: a new version from Start, following the one in effect today. Start is this cycle's first
    //   day for a plain edit, or a moved start (later: the days before it stay with the old version;
    //   earlier: it takes over the previous cycle's last days).
    // A start can't move to or before the start of the version it follows.
    // (Ownership, missing schedules and the version check arrive in chunk I6.)
    private static void EditSchedule(PendingSave save, ScheduleChange change, string prefix)
    {
        var name = change.Name?.Trim();
        if (!ValidateState(save, change, name, prefix))
            return;

        var schedule = save.Schedules[change.Id!.Value];
        var versions = save.VersionsOf(schedule.Id);
        var start = change.Start!.Value;
        var (inPlace, previous) = VersionToChange(versions, save.Today);

        if (previous is not null && start <= previous.EffectiveFrom)
        {
            save.Errors[$"{prefix}.start"] = [$"The start can't move to or before {previous.EffectiveFrom:yyyy-MM-dd}."];
            return;
        }

        if (inPlace is not null)
        {
            inPlace.Name = name!;
            inPlace.EffectiveFrom = start;
            inPlace.CycleLengthDays = (short)change.CycleLength!.Value;
        }
        else
        {
            save.Db.ScheduleVersions.Add(new ScheduleVersion
            {
                Id = Guid.CreateVersion7(),
                ScheduleId = schedule.Id,
                ParentId = previous!.Id,
                Name = name!,
                EffectiveFrom = start,
                CycleLengthDays = (short)change.CycleLength!.Value,
                CreatedAt = save.Now,
            });
        }

        schedule.Version++;
    }

    // Which version an edit changes in place (null: a new version is added), and the version the changed
    // or new one follows (null: it's the first version).
    private static (ScheduleVersion? InPlace, ScheduleVersion? Previous) VersionToChange(
        List<ScheduleVersion> versions, DateOnly today)
    {
        ScheduleVersion? Before(ScheduleVersion version) =>
            versions.Where(v => v.EffectiveFrom < version.EffectiveFrom).MaxBy(v => v.EffectiveFrom);

        var upcoming = versions.Where(v => v.EffectiveFrom > today).MinBy(v => v.EffectiveFrom);
        if (upcoming is not null)
            return (upcoming, Before(upcoming));

        var resolved = ScheduleCycles.Resolve([.. versions.Select(v => v.Setup)], today);
        var current = versions.Single(v => v.EffectiveFrom == resolved.Version.EffectiveFrom);
        return current.EffectiveFrom == resolved.Cycle.First
            ? (current, Before(current))
            : (null, current);
    }

    // A delete: the schedule is soft-deleted. Chunk I6.
    private static void DeleteSchedule(PendingSave save, ScheduleChange change, string prefix) =>
        throw new NotImplementedException();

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
