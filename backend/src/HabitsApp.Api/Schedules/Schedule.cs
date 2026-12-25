namespace HabitsApp.Api.Schedules;

// A schedule's lasting identity: a row in habits.schedules. What it holds (name, start, cycle length)
// lives in its versions, one per cycle it was changed in. Deleting is soft.
public class Schedule
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }

    // The concurrency counter for edit-mode Save: a save must send the revision it was based on,
    // and every save that changes the schedule bumps it. (Not a ScheduleVersion: those are periods of settings.)
    // Still "version" in the database and the API JSON until PR #41, phase 2.
    public int Revision { get; set; }

    // Where the schedule sits among the user's schedules (shown as tabs). One position per active schedule.
    public short Position { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
}
