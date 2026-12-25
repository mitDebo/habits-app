using HabitsApp.Api.Profiles;
using HabitsApp.Api.Schedules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HabitsApp.Api.Data.Configurations;

public sealed class ScheduleConfiguration : IEntityTypeConfiguration<Schedule>
{
    public void Configure(EntityTypeBuilder<Schedule> schedule)
    {
        schedule.ToTable("schedules");

        schedule.HasKey(s => s.Id).HasName("pk_schedules");
        schedule.Property(s => s.Id).HasColumnName("id").ValueGeneratedNever();
        schedule.Property(s => s.UserId).HasColumnName("user_id");
        // EF also checks the revision on every update (UPDATE … WHERE version = the one read), so two saves
        // racing past the explicit check still can't both win. The column is renamed in PR #41, phase 2.
        schedule.Property(s => s.Revision).HasColumnName("version").IsConcurrencyToken();
        schedule.Property(s => s.Position).HasColumnName("position");
        schedule.Property(s => s.CreatedAt).HasColumnName("created_at");
        schedule.Property(s => s.DeletedAt).HasColumnName("deleted_at");

        // Deleted schedules are invisible everywhere unless a query opts out (IgnoreQueryFilters).
        schedule.HasQueryFilter(s => s.DeletedAt == null);

        schedule.HasOne<Profile>().WithMany().HasForeignKey(s => s.UserId)
            .HasConstraintName("fk_schedules_profiles_user_id").OnDelete(DeleteBehavior.Restrict);

        schedule.HasIndex(s => s.UserId, "ix_schedules_user_id");

        // One order for a user's active schedules: no two share a position.
        schedule.HasIndex(s => new { s.UserId, s.Position }, "ux_schedules_user_id_position_active")
            .IsUnique().HasFilter("deleted_at IS NULL");
    }
}
