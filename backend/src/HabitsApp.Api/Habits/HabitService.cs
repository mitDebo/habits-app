using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HabitsApp.Api.Data;
using HabitsApp.Api.Json;
using HabitsApp.Api.Outcomes;
using HabitsApp.Api.Schedules;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.Habits;

// The rules for a user's habits: creating one, and listing the current ones.
public sealed class HabitService(HabitsDbContext db, TimeProvider clock, ScheduleService schedules)
{
    // A habit to create. Settings stay raw JSON until the kind is known, so a bad kind is a clean error on "kind".
    public sealed record NewHabit(
        string? Name,
        string? Kind,
        JsonElement? Settings
    );

    // A habit as it stands, with the active schedules it's in (their ids, in the schedules' order).
    public sealed record CurrentHabit(
        Habit Habit,
        IReadOnlyList<Guid> Schedules
    );

    // Settings JSON, both ways. Strict on the way in (a missing step, a null emoji or "step": "lots" is
    // an error, not a silent default); unset optional fields are left out on the way out.
    private static readonly JsonSerializerOptions SettingsJson = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement;

    // Create a habit: its first version, which is its own root. Not found when there's no profile yet.
    public async Task<Outcome<Habit>> CreateAsync(Guid userId, NewHabit input, CancellationToken ct)
    {
        if (!await db.Profiles.AnyAsync(p => p.UserId == userId, ct))
            return Outcome<Habit>.NotFound();

        var name = input.Name?.Trim();
        var errors = new Dictionary<string, string[]>(HabitRules.ValidateName(name));

        HabitSettings? settings = null;
        if (input.Kind is null || !HabitRules.Kinds.Contains(input.Kind))
        {
            errors["kind"] = [$"The kind must be one of: {string.Join(", ", HabitRules.Kinds)}."];
        }
        else if (UnknownFields.Find(SettingsSource(input.Settings), SettingsType(input.Kind), SettingsJson)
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

        if (errors.Count > 0)
            return Outcome<Habit>.Invalid(errors);

        var id = Guid.CreateVersion7();
        var habit = new Habit
        {
            Id = id,
            UserId = userId,
            RootId = id,
            Kind = input.Kind!,
            Name = name!,
            Settings = JsonSerializer.Serialize(settings!, settings!.GetType(), SettingsJson),
            CreatedAt = clock.GetUtcNow(),
        };
        db.Habits.Add(habit);
        await db.SaveChangesAsync(ct);

        return habit;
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
            return (HabitSettings?)SettingsSource(json).Deserialize(SettingsType(kind), SettingsJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static Type SettingsType(string kind) => kind switch
    {
        "toggle" => typeof(ToggleSettings),
        "number" => typeof(NumberSettings),
        "choice" => typeof(ChoiceSettings),
        _ => throw new UnreachableException($"No settings type for the \"{kind}\" kind."),
    };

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
