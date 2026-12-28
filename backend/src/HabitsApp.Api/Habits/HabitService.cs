using System.Diagnostics;
using System.Text.Json;
using HabitsApp.Api.Data;
using HabitsApp.Api.Json;
using HabitsApp.Api.Outcomes;
using HabitsApp.Api.Schedules;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HabitsApp.Api.Habits;

// The rules for a user's habits: creating, editing, and listing the current ones.
public sealed class HabitService(HabitsDbContext db, TimeProvider clock, ScheduleService schedules)
{
    // A habit's full state, to create it or edit it. Settings stay raw JSON until the kind is known, so a bad kind is a
    // clean error on "kind".
    public sealed record HabitState(
        string? Name,
        string? Kind,
        JsonElement? Settings
    );

    // A habit as it stands, with the active schedules it's in (their ids, in the schedules' order).
    public sealed record CurrentHabit(
        Habit Habit,
        IReadOnlyList<Guid> Schedules
    );

    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement;

    // Create a habit: its first version, which is its own root. Not found when there's no profile yet.
    public async Task<Outcome<Habit>> CreateAsync(Guid userId, HabitState input, CancellationToken ct)
    {
        if (!await db.Profiles.AnyAsync(p => p.UserId == userId, ct))
            return Outcome<Habit>.NotFound();

        var (errors, name, settings) = ReadState(input);
        if (errors.Count > 0)
            return Outcome<Habit>.Invalid(errors);

        var id = Guid.CreateVersion7();
        var habit = new Habit
        {
            Id = id,
            UserId = userId,
            RootId = id,
            Kind = input.Kind!,
            Name = name,
            Settings = settings,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Habits.Add(habit);
        await db.SaveChangesAsync(ct);

        return habit;
    }

    // Edit a habit: the full new state, checked like a new one; the kind can't change. The current version is updated
    // in place unless a result has been recorded since it was created (cleared results don't count): then the edit
    // makes a new version (same root id, parent = the old one, which is marked superseded), so the cycles that used
    // the old one keep it. No actual change writes nothing. Not found when it isn't the user's current habit.
    public async Task<Outcome<CurrentHabit>> UpdateAsync(Guid userId, Guid habitId, HabitState input, CancellationToken ct)
    {
        var current = await db.Habits.SingleOrDefaultAsync(
            h => h.UserId == userId && h.RootId == habitId && h.SupersededAt == null, ct);
        if (current is null)
            return Outcome<CurrentHabit>.NotFound();

        var (errors, name, settings) = ReadState(input);
        if (input.Kind is { } kind && HabitRules.Kinds.Contains(kind) && kind != current.Kind)
            errors["kind"] = ["A habit's kind can't change."];
        if (errors.Count > 0)
            return Outcome<CurrentHabit>.Invalid(errors);

        if (name != current.Name || !SameJson(settings, current.Settings))
        {
            var inUse = await db.Results.AnyAsync(r => r.RootHabitId == habitId && r.UpdatedAt >= current.CreatedAt, ct);
            if (!inUse)
            {
                current.Name = name;
                current.Settings = settings;
                await db.SaveChangesAsync(ct);
            }
            else if (await NewVersion(current, name, settings, ct) is { } next)
            {
                current = next;
            }
            else
            {
                return Outcome<CurrentHabit>.Conflict();
            }
        }

        var schedulesOf = await schedules.SchedulesOfHabitsAsync(userId, ct);
        return new CurrentHabit(current, schedulesOf.GetValueOrDefault(current.RootId) ?? []);
    }

    // Delete a habit (by its root id): every version in its chain is marked deleted, so it's gone everywhere it's read.
    // Nothing else is written: its schedule rows and results stay, and are filtered out when read. 404 when it isn't
    // the caller's, doesn't exist or was already deleted.
    public async Task<Outcome<bool>> DeleteAsync(Guid userId, Guid habitId, CancellationToken ct)
    {
        var versions = await db.Habits.Where(h => h.UserId == userId && h.RootId == habitId).ToListAsync(ct);
        if (versions.Count == 0)
            return Outcome<bool>.NotFound();

        var now = clock.GetUtcNow();
        foreach (var version in versions)
            version.DeletedAt = now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    // Supersedes the current version and adds the next one, in one transaction. Superseding is saved first: only one
    // version per habit may be current (a unique index), so the new one can't be written while the old one still is.
    // Null when another edit made a new version at the same moment (that index refused this one).
    private async Task<Habit?> NewVersion(Habit current, string name, string settings, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var next = new Habit
        {
            Id = Guid.CreateVersion7(),
            UserId = current.UserId,
            RootId = current.RootId,
            ParentId = current.Id,
            Kind = current.Kind,
            Name = name,
            Settings = settings,
            CreatedAt = now,
        };

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            current.SupersededAt = now;
            await db.SaveChangesAsync(ct);
            db.Habits.Add(next);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return next;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return null;
        }
    }

    // A habit's state as sent (for creating or editing), checked: errors keyed by field, or the trimmed name and the
    // cleaned settings as stored JSON.
    private static (Dictionary<string, string[]> Errors, string Name, string Settings) ReadState(HabitState input)
    {
        var name = input.Name?.Trim();
        var errors = new Dictionary<string, string[]>(HabitRules.ValidateName(name));

        HabitSettings? settings = null;
        if (input.Kind is null || !HabitRules.Kinds.Contains(input.Kind))
        {
            errors["kind"] = [$"The kind must be one of: {string.Join(", ", HabitRules.Kinds)}."];
        }
        else if (UnknownFields.Find(SettingsSource(input.Settings), HabitSettings.TypeFor(input.Kind), StrictJson.Options)
                 is { Count: > 0 } unknown)
        {
            foreach (var path in unknown)
                errors[$"settings.{path}"] = [UnknownFields.Message];
        }
        else if (ReadSettings(input.Kind, input.Settings) is { } read)
        {
            settings = Clean(read);
            foreach (var (field, messages) in HabitRules.ValidateSettings(settings))
                errors[field] = messages;
        }
        else
        {
            errors["settings"] = [$"These aren't valid settings for a {input.Kind} habit."];
        }

        return errors.Count > 0
            ? (errors, "", "")
            : (errors, name!, JsonSerializer.Serialize(settings!, settings!.GetType(), StrictJson.Options));
    }

    // Two JSON texts with the same content (the database may store keys in another order).
    private static bool SameJson(string a, string b)
    {
        using var first = JsonDocument.Parse(a);
        using var second = JsonDocument.Parse(b);
        return JsonElement.DeepEquals(first.RootElement, second.RootElement);
    }

    // The user's habits: current versions only (deleted ones are filtered out by the model), oldest first,
    // each with the schedules it's in.
    public async Task<List<CurrentHabit>> ListAsync(Guid userId, CancellationToken ct)
    {
        var habits = await db.Habits
            .Where(h => h.UserId == userId && h.SupersededAt == null)
            .OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
            .ToListAsync(ct);
        var schedulesOf = await schedules.SchedulesOfHabitsAsync(userId, ct);
        return [.. habits.Select(h => new CurrentHabit(h, schedulesOf.GetValueOrDefault(h.RootId) ?? []))];
    }

    // One of the user's habits by its lasting id (root id): its current version. Not found when it isn't the
    // user's, doesn't exist or was deleted, all alike, so another user's habit looks exactly like a missing one.
    public async Task<Outcome<CurrentHabit>> GetAsync(Guid userId, Guid habitId, CancellationToken ct)
    {
        var habit = await db.Habits.SingleOrDefaultAsync(
            h => h.UserId == userId && h.RootId == habitId && h.SupersededAt == null, ct);
        if (habit is null)
            return Outcome<CurrentHabit>.NotFound();

        var schedulesOf = await schedules.SchedulesOfHabitsAsync(userId, ct);
        return new CurrentHabit(habit, schedulesOf.GetValueOrDefault(habit.RootId) ?? []);
    }

    // The settings as sent, or {} when they were left out.
    private static JsonElement SettingsSource(JsonElement? json) =>
        json is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } given ? given : EmptyObject;

    // Reads the settings for the kind; missing settings count as {} (a toggle's defaults are enough,
    // a number or choice then fails for its missing step or options). Null when they can't be read.
    private static HabitSettings? ReadSettings(string kind, JsonElement? json)
    {
        try
        {
            return (HabitSettings?)SettingsSource(json).Deserialize(HabitSettings.TypeFor(kind), StrictJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Trims optional text and turns blank text into "not set", before validation.
    private static HabitSettings Clean(HabitSettings settings) => settings switch
    {
        ToggleSettings toggle => toggle,
        NumberSettings number => number with
        {
            Unit = Clean(number.Unit),
            MinLabel = Clean(number.MinLabel),
            MaxLabel = Clean(number.MaxLabel),
        },
        ChoiceSettings choice => choice with
        {
            Options = [.. choice.Options.Select(o => o with { Name = Clean(o.Name) })],
        },
        _ => throw new UnreachableException($"No cleaning for {settings.GetType().Name}."),
    };

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
