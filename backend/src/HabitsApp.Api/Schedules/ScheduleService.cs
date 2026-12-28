using HabitsApp.Api.Data;
using HabitsApp.Api.Habits;
using HabitsApp.Api.Outcomes;
using HabitsApp.Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HabitsApp.Api.Schedules;

// The rules for a user's schedules: how they stand today, and edit-mode Save.
public sealed class ScheduleService(HabitsDbContext db, TimeProvider clock)
{
    // One schedule in an edit-mode Save. No id: a new schedule. Id + revision: an edit (full new state),
    // or a delete when Deleted is true. Start is the first day of the current cycle after the save.
    // Habits: the schedule's habits in order; null on an edit leaves them as they are.
    public sealed record Change(
        Guid? Id,
        int? Revision,
        string? Name,
        DateOnly? Start,
        int? CycleLength,
        bool Deleted,
        IReadOnlyList<HabitChange>? Habits
    );

    // One habit in a change: its id (root id) and removed days, as positions in the cycle after the save.
    public sealed record HabitChange(
        Guid? HabitId,
        IReadOnlyList<int>? RemovedDays
    );

    // A habit as a schedule shows it: the habit's current name, kind and settings (JSON), and its removed days there.
    public sealed record HabitInSchedule(
        Guid HabitId,
        string Name,
        string Kind,
        string Settings,
        IReadOnlyList<int> RemovedDays
    );

    // A past cycle and the habits it had.
    public sealed record PastCycle(
        Cycle Cycle,
        IReadOnlyList<HabitInSchedule> Habits
    );

    // A schedule as it stands today, with its habits and the cycle before (null when there isn't one).
    public sealed record CurrentSchedule(
        Guid Id,
        int Revision,
        string Name,
        int CycleLength,
        Cycle CurrentCycle,
        bool Started,
        IReadOnlyList<HabitInSchedule> Habits,
        PastCycle? PreviousCycle
    );

    // The user's active schedules as they stand today (in the profile's time zone), oldest first.
    // Not found when there's no profile yet: "today" needs its time zone.
    public async Task<Outcome<List<CurrentSchedule>>> ListAsync(Guid userId, CancellationToken ct)
    {
        var profile = await db.Profiles.FindAsync([userId], ct);
        if (profile is null)
            return Outcome<List<CurrentSchedule>>.NotFound();

        return await CurrentSchedules(profile, ct);
    }

    // For each of the user's habits that is in at least one active schedule, those schedules' ids, in the
    // schedules' order. "In" means in the version the schedule shows today.
    public async Task<Dictionary<Guid, List<Guid>>> SchedulesOfHabitsAsync(Guid userId, CancellationToken ct)
    {
        var profile = await db.Profiles.FindAsync([userId], ct);
        if (profile is null)
            return new();

        return (await CurrentSchedules(profile, ct))
            .SelectMany(s => s.Habits.Select(h => (h.HabitId, ScheduleId: s.Id)))
            .GroupBy(pair => pair.HabitId)
            .ToDictionary(g => g.Key, g => g.Select(pair => pair.ScheduleId).ToList());
    }

    // Edit-mode Save: only the schedules that changed. All or nothing; answers with the full list.
    public async Task<Outcome<List<CurrentSchedule>>> SaveAsync(Guid userId, IReadOnlyList<Change> changes, CancellationToken ct)
    {
        var profile = await db.Profiles.FindAsync([userId], ct);
        if (profile is null)
            return Outcome<List<CurrentSchedule>>.NotFound();

        var lastPosition = await db.Schedules
            .Where(s => s.UserId == profile.UserId)
            .MaxAsync(s => (int?)s.Position, ct) ?? 0;
        var now = clock.GetUtcNow();
        var ids = changes.Where(c => c.Id is not null).Select(c => c.Id!.Value).ToList();
        var existing = await db.Schedules
            .Where(s => s.UserId == profile.UserId && ids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, ct);
        var existingVersions = (await db.ScheduleVersions.Where(v => ids.Contains(v.ScheduleId)).ToListAsync(ct))
            .ToLookup(v => v.ScheduleId);
        // Their habit rows, removed ones included (a habit added back in the same cycle revives its row).
        var versionIds = existingVersions.SelectMany(g => g).Select(v => v.Id).ToList();
        var existingRows = (await db.ScheduleHabits.IgnoreQueryFilters()
            .Where(r => versionIds.Contains(r.ScheduleVersionId)).ToListAsync(ct))
            .ToLookup(r => r.ScheduleVersionId);
        // Which of the habits named in the save are the user's own, current, undeleted habits.
        var habitIds = changes.SelectMany(c => c.Habits ?? []).Select(h => h.HabitId).OfType<Guid>().Distinct().ToList();
        var ownHabits = (await db.Habits
            .Where(h => h.UserId == profile.UserId && h.SupersededAt == null && habitIds.Contains(h.RootId))
            .Select(h => h.RootId).ToListAsync(ct)).ToHashSet();
        var save = new PendingSave(db, profile.UserId, now, ProfileRules.Today(now, profile.TimeZone), lastPosition,
            existing, existingVersions, existingRows, ownHabits);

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

        // All or nothing: any problem with any change rejects the whole save, and nothing staged is written.
        if (save.NotFound)
            return Outcome<List<CurrentSchedule>>.NotFound();
        if (save.Conflict)
            return Outcome<List<CurrentSchedule>>.Conflict();

        var activeAfterSave = await db.Schedules.CountAsync(s => s.UserId == profile.UserId, ct)
            + changes.Count(c => KindOf(c) == ChangeKind.New)
            - changes.Count(c => KindOf(c) == ChangeKind.Delete);
        save.AddErrors("schedules", ScheduleRules.ValidateScheduleCount(activeAfterSave), prefixField: false);

        if (save.Errors.Count > 0)
            return Outcome<List<CurrentSchedule>>.Invalid(save.Errors);

        // One SaveChanges is one transaction. A save that raced another one fails here instead of
        // overwriting it: a revision that changed underneath (EF's concurrency token), or two new
        // schedules taking the same position (the unique index). Either way: 409, nothing written.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Outcome<List<CurrentSchedule>>.Conflict();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Outcome<List<CurrentSchedule>>.Conflict();
        }

        return await CurrentSchedules(profile, ct);
    }

    private enum ChangeKind { New, Edit, Delete }

    // No id: a new schedule. An id with "deleted": a delete. Any other id: an edit.
    private static ChangeKind KindOf(Change change) =>
        change.Id is null ? ChangeKind.New
        : change.Deleted ? ChangeKind.Delete
        : ChangeKind.Edit;

    // What one Save is building up: the changes staged so far and any errors, keyed "schedules[i].field".
    private sealed class PendingSave(
        HabitsDbContext db,
        Guid userId,
        DateTimeOffset now,
        DateOnly today,
        int lastPosition,
        IReadOnlyDictionary<Guid, Schedule> schedules,
        ILookup<Guid, ScheduleVersion> versions,
        ILookup<Guid, ScheduleHabit> rows,
        IReadOnlySet<Guid> ownHabits)
    {
        public HabitsDbContext Db { get; } = db;
        public Guid UserId { get; } = userId;
        public DateTimeOffset Now { get; } = now;
        public DateOnly Today { get; } = today;

        // The user's schedules named in the request, with their versions, loaded up front.
        public IReadOnlyDictionary<Guid, Schedule> Schedules { get; } = schedules;
        public List<ScheduleVersion> VersionsOf(Guid scheduleId) => [.. versions[scheduleId]];

        // A version's habit rows, removed ones included.
        public List<ScheduleHabit> RowsOf(Guid versionId) => [.. rows[versionId]];

        public bool IsOwnHabit(Guid habitId) => ownHabits.Contains(habitId);
        public Dictionary<string, string[]> Errors { get; } = new();

        // A change named a schedule that isn't the user's (or doesn't exist): 404.
        public bool NotFound { get; set; }

        // A change was based on an out-of-date revision of its schedule: 409.
        public bool Conflict { get; set; }

        // New schedules go after the highest active position, in the order sent.
        public int NextPosition() => ++lastPosition;

        public void AddErrors(string prefix, IReadOnlyDictionary<string, string[]> errors, bool prefixField = true)
        {
            foreach (var (field, messages) in errors)
                Errors[prefixField ? $"{prefix}.{field}" : field] = messages;
        }
    }

    // The full state sent for a new or edited schedule: a valid name, a start and a valid cycle length.
    // False (with errors recorded) when anything is missing or invalid.
    private static bool ValidateState(PendingSave save, Change change, string? name, string prefix)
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

    // A new schedule: revision 1, the next position, and its first version from the given start.
    private static void AddSchedule(PendingSave save, Change change, string prefix)
    {
        var name = change.Name?.Trim();
        if (!ValidateState(save, change, name, prefix))
            return;
        var habits = ReadHabits(save, change.Habits ?? [], change.CycleLength!.Value, prefix);
        if (habits is null)
            return;

        var schedule = new Schedule
        {
            Id = Guid.CreateVersion7(),
            UserId = save.UserId,
            Revision = 1,
            Position = save.NextPosition(),
            CreatedAt = save.Now,
        };
        var version = new ScheduleVersion
        {
            Id = Guid.CreateVersion7(),
            ScheduleId = schedule.Id,
            Name = name!,
            EffectiveFrom = change.Start!.Value,
            CycleLengthDays = (short)change.CycleLength!.Value,
            CreatedAt = save.Now,
        };
        save.Db.Schedules.Add(schedule);
        save.Db.ScheduleVersions.Add(version);
        AddRows(save, version.Id, habits);
    }

    // An edit sends the schedule's full new state; Start is the current cycle's first day after the edit.
    // - Not started yet, or a start already moved past today: that upcoming version changes in place.
    // - This cycle already has its own version: that version changes in place (one version per cycle).
    // - Otherwise: a new version from Start, following the one in effect today. Start is this cycle's first
    //   day for a plain edit, or a moved start (later: the days before it stay with the old version;
    //   earlier: it takes over the previous cycle's last days).
    // A start can't move to or before the start of the version it follows.
    // Habits sent replace the version's habits. Left out, they stay: a version changed in place keeps its rows, and a
    // new version starts as a copy of the one it follows. Either way their removed days are re-mapped to the new
    // start and length, so they stay on the same days of the week.
    private static void EditSchedule(PendingSave save, Change change, string prefix)
    {
        if (ExistingSchedule(save, change, prefix) is not { } schedule)
            return;
        var name = change.Name?.Trim();
        if (!ValidateState(save, change, name, prefix))
            return;
        var habits = change.Habits is null ? null : ReadHabits(save, change.Habits, change.CycleLength!.Value, prefix);
        if (change.Habits is not null && habits is null)
            return;

        var versions = save.VersionsOf(schedule.Id);
        var start = change.Start!.Value;
        var (inPlace, previous) = VersionToChange(versions, save.Today);

        if (previous is not null && start <= previous.EffectiveFrom)
        {
            save.Errors[$"{prefix}.start"] = [$"The start can't move to or before {previous.EffectiveFrom:yyyy-MM-dd}."];
            return;
        }

        var length = change.CycleLength!.Value;
        if (inPlace is not null)
        {
            var (fromFirst, fromLength) = (inPlace.EffectiveFrom, (int)inPlace.CycleLengthDays);
            inPlace.Name = name!;
            inPlace.EffectiveFrom = start;
            inPlace.CycleLengthDays = (short)length;

            var rows = save.RowsOf(inPlace.Id);
            if (habits is not null)
                ReplaceRows(save, inPlace.Id, rows, habits);
            else
                foreach (var row in rows.Where(r => r.DeletedAt is null))
                    row.RemovedDays = Shorts(RemovedDays.Remap(
                        row.RemovedDays.Select(d => (int)d), fromFirst, fromLength, start, length));
        }
        else
        {
            var version = new ScheduleVersion
            {
                Id = Guid.CreateVersion7(),
                ScheduleId = schedule.Id,
                ParentId = previous!.Id,
                Name = name!,
                EffectiveFrom = start,
                CycleLengthDays = (short)length,
                CreatedAt = save.Now,
            };
            save.Db.ScheduleVersions.Add(version);
            var copied = save.RowsOf(previous.Id)
                .Where(r => r.DeletedAt is null)
                .OrderBy(r => r.Position)
                .Select(r => (HabitId: r.RootHabitId, RemovedDays: Shorts(RemovedDays.Remap(
                    r.RemovedDays.Select(d => (int)d), previous.EffectiveFrom, previous.CycleLengthDays, start, length))))
                .ToList();
            AddRows(save, version.Id, habits ?? copied);
        }

        schedule.Revision++;
    }

    // The habits sent with a schedule, checked against its cycle length: each must be the user's own (else the save
    // is not found), sent once (else an error on the repeat), with removed days inside the cycle. Null when anything
    // is wrong (recorded on the save); otherwise the habits in order, with their removed days sorted.
    private static List<(Guid HabitId, short[] RemovedDays)>? ReadHabits(
        PendingSave save, IReadOnlyList<HabitChange> habits, int cycleLength, string prefix)
    {
        var errorsBefore = save.Errors.Count;
        var notFound = false;
        var read = new List<(Guid, short[])>();
        var seen = new HashSet<Guid>();
        for (var j = 0; j < habits.Count; j++)
        {
            var field = $"{prefix}.habits[{j}]";
            if (habits[j].HabitId is not { } habitId)
            {
                save.Errors[$"{field}.habitId"] = ["A habit is required."];
                continue;
            }
            if (!seen.Add(habitId))
            {
                save.Errors[$"{field}.habitId"] = ["This habit is already in the schedule."];
                continue;
            }
            if (!save.IsOwnHabit(habitId))
            {
                notFound = true;
                continue;
            }

            var days = habits[j].RemovedDays ?? [];
            var dayErrors = ScheduleRules.ValidateRemovedDays(days, cycleLength);
            if (dayErrors.Count > 0)
            {
                save.AddErrors(field, dayErrors);
                continue;
            }
            read.Add((habitId, Shorts(RemovedDays.Normalize(days))));
        }

        save.NotFound |= notFound;
        return notFound || save.Errors.Count > errorsBefore ? null : read;
    }

    // New rows for a version's habits, in order.
    private static void AddRows(PendingSave save, Guid versionId, List<(Guid HabitId, short[] RemovedDays)> habits)
    {
        for (var i = 0; i < habits.Count; i++)
            save.Db.ScheduleHabits.Add(NewRow(save, versionId, habits[i].HabitId, i, habits[i].RemovedDays));
    }

    // A version changed in place gets exactly the habits sent, in order: existing rows are updated (a removed one is
    // revived), new habits get rows, and rows for habits no longer sent are removed (soft).
    private static void ReplaceRows(
        PendingSave save, Guid versionId, List<ScheduleHabit> rows, List<(Guid HabitId, short[] RemovedDays)> habits)
    {
        for (var i = 0; i < habits.Count; i++)
        {
            var (habitId, removedDays) = habits[i];
            if (rows.FirstOrDefault(r => r.RootHabitId == habitId) is { } row)
            {
                row.DeletedAt = null;
                row.Position = i;
                row.RemovedDays = removedDays;
            }
            else
            {
                save.Db.ScheduleHabits.Add(NewRow(save, versionId, habitId, i, removedDays));
            }
        }

        var kept = habits.Select(h => h.HabitId).ToHashSet();
        foreach (var row in rows.Where(r => r.DeletedAt is null && !kept.Contains(r.RootHabitId)))
            row.DeletedAt = save.Now;
    }

    private static ScheduleHabit NewRow(PendingSave save, Guid versionId, Guid habitId, int position, short[] removedDays) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            ScheduleVersionId = versionId,
            RootHabitId = habitId,
            Position = position,
            RemovedDays = removedDays,
            CreatedAt = save.Now,
        };

    private static short[] Shorts(IEnumerable<int> days) => [.. days.Select(d => (short)d)];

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

        var resolved = ScheduleCycles.Resolve([.. versions.Select(v => v.Pattern)], today);
        var current = versions.Single(v => v.EffectiveFrom == resolved.Pattern.EffectiveFrom);
        return current.EffectiveFrom == resolved.Cycle.First
            ? (current, Before(current))
            : (null, current);
    }

    // A delete: the schedule is soft-deleted (gone from the list; its versions stay as history).
    private static void DeleteSchedule(PendingSave save, Change change, string prefix)
    {
        if (ExistingSchedule(save, change, prefix) is not { } schedule)
            return;

        schedule.DeletedAt = save.Now;
        schedule.Revision++;
    }

    // The user's schedule an edit or delete names, if it exists and the change was based on its current
    // revision. Otherwise null, with the save marked not found (someone else's or missing), as a conflict
    // (stale revision), or with an error (no revision sent).
    private static Schedule? ExistingSchedule(PendingSave save, Change change, string prefix)
    {
        if (!save.Schedules.TryGetValue(change.Id!.Value, out var schedule))
        {
            save.NotFound = true;
            return null;
        }
        if (change.Revision is not { } revision)
        {
            save.Errors[$"{prefix}.revision"] = ["The revision the change was based on is required."];
            return null;
        }
        if (revision != schedule.Revision)
        {
            save.Conflict = true;
            return null;
        }
        return schedule;
    }

    // Every active schedule as it stands today, oldest first.
    private async Task<List<CurrentSchedule>> CurrentSchedules(Profile profile, CancellationToken ct)
    {
        var today = ProfileRules.Today(clock.GetUtcNow(), profile.TimeZone);

        var schedules = await db.Schedules
            .Where(s => s.UserId == profile.UserId)
            .OrderBy(s => s.Position)
            .ToListAsync(ct);
        var ids = schedules.Select(s => s.Id).ToList();
        var versions = (await db.ScheduleVersions.Where(v => ids.Contains(v.ScheduleId)).ToListAsync(ct))
            .ToLookup(v => v.ScheduleId);
        var versionIds = versions.SelectMany(g => g).Select(v => v.Id).ToList();
        var rows = (await db.ScheduleHabits.Where(r => versionIds.Contains(r.ScheduleVersionId)).ToListAsync(ct))
            .ToLookup(r => r.ScheduleVersionId);
        // Every version of those habits: each cycle shows the one it used (see HabitVersions).
        var rootIds = rows.SelectMany(g => g).Select(r => r.RootHabitId).Distinct().ToList();
        var habitVersions = (await db.Habits
            .Where(h => h.UserId == profile.UserId && rootIds.Contains(h.RootId))
            .ToListAsync(ct))
            .ToLookup(h => h.RootId);

        // A schedule version's habits in a cycle, in order, each as the version that cycle used. Deleted habits are
        // filtered out by the model, so they're skipped.
        List<HabitInSchedule> HabitsOf(ScheduleVersion version, Cycle cycle) =>
        [
            .. rows[version.Id]
                .Where(r => habitVersions.Contains(r.RootHabitId))
                .OrderBy(r => r.Position)
                .Select(r => InSchedule(HabitVersions.ForCycle(habitVersions[r.RootHabitId], cycle.Last, profile.TimeZone), r))
        ];

        return [.. schedules.Select(s => AsOf(s, [.. versions[s.Id]], today, HabitsOf))];
    }

    private static HabitInSchedule InSchedule(Habit habit, ScheduleHabit row) =>
        new(habit.RootId, habit.Name, habit.Kind, habit.Settings, [.. row.RemovedDays.Select(d => (int)d)]);

    // What a schedule shows today. Normally the version in effect and the cycle containing today. If a version
    // starts after today (a schedule that hasn't started, or a start moved past today), it shows that
    // upcoming version's first cycle instead, as not started; the days before it stay with the old version.
    // The previous cycle is the one containing the day before the shown cycle, under the version in effect then
    // (cut short where a later version took over); none before the schedule's first start. Each cycle's habits show
    // the habit version that cycle used.
    private static CurrentSchedule AsOf(
        Schedule schedule, List<ScheduleVersion> versions, DateOnly today, Func<ScheduleVersion, Cycle, List<HabitInSchedule>> habitsOf)
    {
        ScheduleVersion shown;
        Cycle cycle;
        bool started;
        var upcoming = versions.Where(v => v.EffectiveFrom > today).MinBy(v => v.EffectiveFrom);
        if (upcoming is not null)
        {
            (shown, cycle, started) = (upcoming, ScheduleCycles.CycleOn(upcoming.Pattern, upcoming.EffectiveFrom), false);
        }
        else
        {
            (shown, cycle) = InEffect(versions, today);
            started = true;
        }

        PastCycle? previousCycle = null;
        var dayBefore = cycle.First.AddDays(-1);
        if (dayBefore >= versions.Min(v => v.EffectiveFrom))
        {
            var (version, previous) = InEffect(versions, dayBefore);
            previousCycle = new PastCycle(previous, habitsOf(version, previous));
        }

        return new(schedule.Id, schedule.Revision, shown.Name, shown.CycleLengthDays, cycle, started, habitsOf(shown, cycle),
            previousCycle);
    }

    // The version in effect on a day, and that day's cycle under it.
    private static (ScheduleVersion Version, Cycle Cycle) InEffect(List<ScheduleVersion> versions, DateOnly day)
    {
        var resolved = ScheduleCycles.Resolve([.. versions.Select(v => v.Pattern)], day);
        return (versions.Single(v => v.EffectiveFrom == resolved.Pattern.EffectiveFrom), resolved.Cycle);
    }
}
