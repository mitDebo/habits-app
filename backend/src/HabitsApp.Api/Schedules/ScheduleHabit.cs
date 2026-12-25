namespace HabitsApp.Api.Schedules;

// A habit in one schedule version: a row in habits.habits_x_schedules. Each new version gets its own copy of
// these rows, so a version's habits never change once its cycles are over. Removing is soft; re-adding the habit
// in the same version revives its row.
public class ScheduleHabit
{
    public Guid Id { get; set; }
    public Guid ScheduleVersionId { get; set; }

    // The habit's lasting identity (its root id); which of its versions applies is worked out per day.
    public Guid RootHabitId { get; set; }

    // Its row in the schedule's list, from 0.
    public int Position { get; set; }

    // Positions in the cycle (0 = its first day) with nothing expected; sorted, each once.
    public short[] RemovedDays { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
