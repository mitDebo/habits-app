using System.Text.Json;
using HabitsApp.Api.Data;
using HabitsApp.Api.Habits;
using HabitsApp.Api.Json;
using HabitsApp.Api.Outcomes;
using HabitsApp.Api.Profiles;
using HabitsApp.Api.Schedules;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HabitsApp.Api.Recording;

// The rules for recording: a day's value for a habit, clearing it, and reading results back.
// A day is recordable only if it isn't in the future (profile's time zone) and is in the shown current cycle of an
// active schedule holding the habit, not a removed day there. Finished cycles are closed.
public sealed class ResultService(HabitsDbContext db, TimeProvider clock, ScheduleService schedules)
{
    public const int MaxRangeDays = 400;

    // Record a day: the value is read for the habit's kind, checked against its current settings, and replaces any
    // value already there (a cleared day's row is revived). Not found when the habit isn't the user's current one.
    public async Task<Outcome<Result>> RecordAsync(Guid userId, Guid habitId, DateOnly date, JsonElement json, CancellationToken ct)
    {
        if (await CurrentHabit(userId, habitId, ct) is not { } habit)
            return Outcome<Result>.NotFound();

        var valueType = ValueType(habit.Kind);
        var unknown = UnknownFields.Find(json, valueType, StrictJson.Options);
        if (unknown.Count > 0)
            return Outcome<Result>.Invalid(unknown.Distinct().ToDictionary(path => path, _ => new[] { UnknownFields.Message }));
        if (Read(json, valueType) is not { } value)
            return Outcome<Result>.Invalid(ValidationError.On(ValueField(habit.Kind), ExpectedValue(habit.Kind)));

        var errors = ResultRules.Validate(HabitSettings.Of(habit), value);
        if (errors.Count > 0)
            return Outcome<Result>.Invalid(errors);
        if (await ClosedBecause(userId, habitId, date, ct) is { } reason)
            return Outcome<Result>.Invalid(ValidationError.On("date", reason));

        var now = clock.GetUtcNow();
        var stored = JsonSerializer.Serialize(value, value.GetType(), StrictJson.Options);
        var result = await db.Results.IgnoreQueryFilters()
            .SingleOrDefaultAsync(r => r.RootHabitId == habitId && r.Date == date, ct);
        if (result is null)
        {
            result = new Result
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                RootHabitId = habitId,
                Date = date,
                Value = stored,
                CreatedAt = now,
                UpdatedAt = now,
            };
            db.Results.Add(result);
        }
        else
        {
            result.Value = stored;
            result.UpdatedAt = now;
            result.DeletedAt = null;
        }

        // Two first recordings of the same day racing: the unique index lets one win; the other is a conflict.
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return Outcome<Result>.Conflict();
        }
        return result;
    }

    // Clear a day (soft). Clearing an empty day changes nothing. Same day rules as recording.
    public async Task<Outcome<bool>> ClearAsync(Guid userId, Guid habitId, DateOnly date, CancellationToken ct)
    {
        if (await CurrentHabit(userId, habitId, ct) is null)
            return Outcome<bool>.NotFound();
        if (await ClosedBecause(userId, habitId, date, ct) is { } reason)
            return Outcome<bool>.Invalid(ValidationError.On("date", reason));

        if (await db.Results.SingleOrDefaultAsync(r => r.RootHabitId == habitId && r.Date == date, ct) is { } result)
        {
            var now = clock.GetUtcNow();
            result.DeletedAt = now;
            result.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return true;
    }

    // The user's results from one day to another (both included, at most 400 days), for every habit: also those
    // currently left out of a schedule, and those of finished cycles (shown read-only).
    public async Task<Outcome<List<Result>>> ListAsync(Guid userId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        if (from is null)
            errors["from"] = ["A first day is required."];
        if (to is null)
            errors["to"] = ["A last day is required."];
        if (errors.Count > 0)
            return Outcome<List<Result>>.Invalid(errors);

        var (first, last) = (from!.Value, to!.Value);
        if (last < first)
            return Outcome<List<Result>>.Invalid(ValidationError.On("to", "The last day can't be before the first."));
        if (last.DayNumber - first.DayNumber + 1 > MaxRangeDays)
            return Outcome<List<Result>>.Invalid(ValidationError.On("to", $"At most {MaxRangeDays} days at a time."));

        // A deleted habit's results stay in the table but aren't listed: only habits with a version left (the model
        // filters deleted ones out) count.
        return await db.Results
            .Where(r => r.UserId == userId && r.Date >= first && r.Date <= last)
            .Where(r => db.Habits.Any(h => h.RootId == r.RootHabitId))
            .OrderBy(r => r.Date).ThenBy(r => r.RootHabitId)
            .ToListAsync(ct);
    }

    // The user's current version of the habit; null when it isn't theirs, doesn't exist or was deleted.
    private Task<Habit?> CurrentHabit(Guid userId, Guid habitId, CancellationToken ct) =>
        db.Habits.SingleOrDefaultAsync(h => h.UserId == userId && h.RootId == habitId && h.SupersededAt == null, ct);

    // Why the day can't be recorded or cleared, or null when it can.
    private async Task<string?> ClosedBecause(Guid userId, Guid habitId, DateOnly date, CancellationToken ct)
    {
        var profile = await db.Profiles.SingleAsync(p => p.UserId == userId, ct);
        if (date > ProfileRules.Today(clock.GetUtcNow(), profile.TimeZone))
            return "That day hasn't happened yet.";

        var current = (await schedules.ListAsync(userId, ct)).Value;
        var holding = current
            .Where(s => s.Started && date >= s.CurrentCycle.First && date <= s.CurrentCycle.Last)
            .Select(s => (Schedule: s, Habit: s.Habits.FirstOrDefault(h => h.HabitId == habitId)))
            .Where(pair => pair.Habit is not null)
            .ToList();
        if (holding.Count == 0)
            return "That day is closed: it isn't in an open cycle of a schedule holding this habit.";
        if (holding.All(pair => pair.Habit!.RemovedDays.Contains(date.DayNumber - pair.Schedule.CurrentCycle.First.DayNumber)))
            return "Nothing is expected for this habit that day.";
        return null;
    }

    // The value record for a kind, and the field a value of that kind is named by.
    private static Type ValueType(string kind) => kind switch
    {
        "toggle" => typeof(ToggleValue),
        "number" => typeof(NumberValue),
        _ => typeof(ChoiceValue),
    };

    private static string ValueField(string kind) => kind switch
    {
        "toggle" => "toggled",
        "number" => "number",
        _ => "emoji",
    };

    private static string ExpectedValue(string kind) => kind switch
    {
        "toggle" => """A toggle's value is { "toggled": true }.""",
        "number" => """A number's value is { "number": 7.5 }.""",
        _ => """A choice's value is { "emoji": "🥗" }, one of its options.""",
    };

    // The value read strictly for its type; null when it can't be (missing, null or the wrong type).
    private static ResultValue? Read(JsonElement json, Type type)
    {
        try
        {
            return (ResultValue?)json.Deserialize(type, StrictJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
