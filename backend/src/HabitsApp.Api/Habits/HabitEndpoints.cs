using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using HabitsApp.Api.Auth;
using HabitsApp.Api.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HabitsApp.Api.Habits;

public static class HabitEndpoints
{
    // POST body. Settings stay raw JSON until the kind is known, so a bad kind is a clean 400 on "kind".
    public sealed record CreateHabitRequest(string? Name, string? Kind, JsonElement? Settings);

    // What both endpoints return. Id is the habit's lasting identity (its root id).
    // Schedules is always empty until slice 4 puts habits into schedules.
    public sealed record HabitResponse(
        Guid Id, string Kind, string Name, JsonElement Settings, IReadOnlyList<Guid> Schedules);

    // Settings JSON, both ways. Strict on the way in (a missing step, a null emoji or "step": "lots" is
    // an error, not a silent default); unset optional fields are left out on the way out.
    private static readonly JsonSerializerOptions SettingsJson = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonElement EmptyObject = JsonDocument.Parse("{}").RootElement;

    // Handler parameters always say where they come from: [FromBody], [FromServices], [FromRoute],
    // [FromQuery]. ClaimsPrincipal and CancellationToken come from the request and take no attribute.
    public static IEndpointRouteBuilder MapHabitEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/habits", CreateHabit);
        app.MapGet("/api/habits", ListHabits);
        return app;
    }

    // Create a habit: its first version, which is its own root. 201 with the habit.
    private static async Task<IResult> CreateHabit(
        [FromBody] CreateHabitRequest body,
        ClaimsPrincipal user,
        [FromServices] HabitsDbContext db,
        [FromServices] TimeProvider clock,
        CancellationToken ct)
    {
        var userId = user.UserId();
        if (!await db.Profiles.AnyAsync(p => p.UserId == userId, ct))
            return Results.NotFound();

        var name = body.Name?.Trim();
        var errors = new Dictionary<string, string[]>(HabitRules.ValidateName(name));

        HabitSettings? settings = null;
        if (body.Kind is null || !HabitRules.Kinds.Contains(body.Kind))
        {
            errors["kind"] = [$"The kind must be one of: {string.Join(", ", HabitRules.Kinds)}."];
        }
        else if (ReadSettings(body.Kind, body.Settings) is { } read)
        {
            settings = Clean(read);
            foreach (var (field, messages) in HabitRules.ValidateSettings(settings))
                errors[field] = messages;
        }
        else
        {
            errors["settings"] = [$"These aren't valid settings for a {body.Kind} habit."];
        }

        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var id = Guid.CreateVersion7();
        var habit = new Habit
        {
            Id = id,
            UserId = userId,
            RootId = id,
            Kind = body.Kind!,
            Name = name!,
            Settings = JsonSerializer.Serialize(settings!, settings!.GetType(), SettingsJson),
            CreatedAt = clock.GetUtcNow(),
        };
        db.Habits.Add(habit);
        await db.SaveChangesAsync(ct);

        return Results.Created($"/api/habits/{habit.RootId}", ToResponse(habit));
    }

    // The user's habits: current versions only (deleted ones are filtered out by the model), oldest first.
    private static async Task<IResult> ListHabits(
        ClaimsPrincipal user,
        [FromServices] HabitsDbContext db,
        CancellationToken ct)
    {
        var userId = user.UserId();
        var habits = await db.Habits
            .Where(h => h.UserId == userId && h.SupersededAt == null)
            .OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
            .ToListAsync(ct);

        return Results.Ok(habits.Select(ToResponse).ToList());
    }

    // Reads the settings for the kind; missing settings count as {} (a toggle's defaults are enough,
    // a number or choice then fails for its missing step or options). Null when they can't be read.
    private static HabitSettings? ReadSettings(string kind, JsonElement? json)
    {
        var source = json is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } given
            ? given
            : EmptyObject;
        try
        {
            return (HabitSettings?)source.Deserialize(SettingsType(kind), SettingsJson);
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

    private static HabitResponse ToResponse(Habit habit)
    {
        using var settings = JsonDocument.Parse(habit.Settings);
        return new HabitResponse(habit.RootId, habit.Kind, habit.Name, settings.RootElement.Clone(), []);
    }
}
