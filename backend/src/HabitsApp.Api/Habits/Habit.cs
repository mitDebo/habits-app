namespace HabitsApp.Api.Habits;

// One version of a habit: a row in habits.habits. Editing what old results mean adds a new
// version (same RootId, ParentId = the version it replaced); deleting is soft.
public class Habit
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    // The habit's lasting identity: the first version's id (the first version points at itself).
    public Guid RootId { get; set; }

    // The version this one replaced; null for the first version.
    public Guid? ParentId { get; set; }

    public required string Kind { get; set; }
    public required string Name { get; set; }

    // The kind's settings as JSON (a jsonb column), validated by HabitRules before saving.
    public required string Settings { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    // Set when a newer version replaces this one; null for the current version.
    public DateTimeOffset? SupersededAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
}
