namespace HabitsApp.Api.Schedules;

// A schedule's settings from one cycle on: a row in habits.schedule_versions. The version in effect on a day
// is the one with the latest EffectiveFrom on or before it (see ScheduleCycles.Resolve).
public class ScheduleVersion
{
    public Guid Id { get; set; }
    public Guid ScheduleId { get; set; }

    // The version this one replaced; null for the first version.
    public Guid? ParentId { get; set; }

    public required string Name { get; set; }

    // The first day of the cycle it took over from: the anchor its cycles count from.
    public DateOnly EffectiveFrom { get; set; }

    public short CycleLengthDays { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public CyclePattern Pattern => new(EffectiveFrom, CycleLengthDays);
}
