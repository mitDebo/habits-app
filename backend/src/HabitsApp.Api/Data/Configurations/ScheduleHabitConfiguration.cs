using HabitsApp.Api.Habits;
using HabitsApp.Api.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HabitsApp.Api.Data.Configurations;

public sealed class ScheduleHabitConfiguration : IEntityTypeConfiguration<ScheduleHabit>
{
    public void Configure(EntityTypeBuilder<ScheduleHabit> row)
    {
        row.ToTable("habits_x_schedules");

        row.HasKey(r => r.Id).HasName("pk_habits_x_schedules");
        row.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        row.Property(r => r.ScheduleVersionId).HasColumnName("schedule_version_id");
        row.Property(r => r.RootHabitId).HasColumnName("root_habit_id");
        row.Property(r => r.Position).HasColumnName("position");
        row.Property(r => r.RemovedDays).HasColumnName("removed_days").HasColumnType("smallint[]");
        row.Property(r => r.CreatedAt).HasColumnName("created_at");
        row.Property(r => r.DeletedAt).HasColumnName("deleted_at");

        // Removed habits are invisible unless a query opts out (IgnoreQueryFilters), as when reviving one.
        row.HasQueryFilter(r => r.DeletedAt == null);

        // Foreign keys stay inside the habits schema; nothing is ever hard-deleted, so no cascades.
        row.HasOne<ScheduleVersion>().WithMany().HasForeignKey(r => r.ScheduleVersionId)
            .HasConstraintName("fk_habits_x_schedules_schedule_versions_schedule_version_id").OnDelete(DeleteBehavior.Restrict);
        row.HasOne<Habit>().WithMany().HasForeignKey(r => r.RootHabitId)
            .HasConstraintName("fk_habits_x_schedules_habits_root_habit_id").OnDelete(DeleteBehavior.Restrict);

        // A habit is in a version at most once; it also serves as the schedule_version_id foreign key's index.
        row.HasIndex(r => new { r.ScheduleVersionId, r.RootHabitId }, "ux_habits_x_schedules_version_habit_active")
            .IsUnique().HasFilter("deleted_at IS NULL");
        row.HasIndex(r => r.RootHabitId, "ix_habits_x_schedules_root_habit_id");
    }
}
