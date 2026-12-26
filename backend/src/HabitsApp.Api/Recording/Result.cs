namespace HabitsApp.Api.Recording;

// What was recorded for a habit on a day: a row in habits.results. It belongs to the habit (its root id), not to a
// schedule, so it shows on every schedule holding the habit. One per habit and day; clearing is soft, and recording
// the day again revives the row.
public class Result
{
    public Guid Id { get; set; }

    // Kept on the row for simple "own rows only" queries.
    public Guid UserId { get; set; }

    public Guid RootHabitId { get; set; }
    public DateOnly Date { get; set; }

    // The value as JSON (a jsonb column), shaped by the habit's kind: { "toggled" }, { "number" } or { "emoji" }.
    public required string Value { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
