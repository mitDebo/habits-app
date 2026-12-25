using HabitsApp.Api.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HabitsApp.Api.Data.Configurations;

public sealed class ScheduleVersionConfiguration : IEntityTypeConfiguration<ScheduleVersion>
{
    public void Configure(EntityTypeBuilder<ScheduleVersion> version)
    {
        version.ToTable("schedule_versions", table =>
            table.HasCheckConstraint("ck_schedule_versions_cycle_length_days",
                $"cycle_length_days BETWEEN {ScheduleRules.MinCycleLength} AND {ScheduleRules.MaxCycleLength}"));

        version.HasKey(v => v.Id).HasName("pk_schedule_versions");
        version.Property(v => v.Id).HasColumnName("id").ValueGeneratedNever();
        version.Property(v => v.ScheduleId).HasColumnName("schedule_id");
        version.Property(v => v.ParentId).HasColumnName("parent_id");
        version.Property(v => v.Name).HasColumnName("name");
        version.Property(v => v.EffectiveFrom).HasColumnName("effective_from");
        version.Property(v => v.CycleLengthDays).HasColumnName("cycle_length_days");
        version.Property(v => v.CreatedAt).HasColumnName("created_at");
        version.Ignore(v => v.Pattern);

        // Foreign keys stay inside the habits schema; nothing is ever hard-deleted, so no cascades.
        version.HasOne<Schedule>().WithMany().HasForeignKey(v => v.ScheduleId)
            .HasConstraintName("fk_schedule_versions_schedules_schedule_id").OnDelete(DeleteBehavior.Restrict);
        version.HasOne<ScheduleVersion>().WithMany().HasForeignKey(v => v.ParentId)
            .HasConstraintName("fk_schedule_versions_schedule_versions_parent_id").OnDelete(DeleteBehavior.Restrict);

        // One version per cycle; it also serves as the schedule_id foreign key's index.
        version.HasIndex(v => new { v.ScheduleId, v.EffectiveFrom }, "ux_schedule_versions_schedule_id_effective_from")
            .IsUnique();
        version.HasIndex(v => v.ParentId, "ix_schedule_versions_parent_id");
    }
}
