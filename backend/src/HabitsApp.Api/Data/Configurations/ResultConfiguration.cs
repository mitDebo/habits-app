using HabitsApp.Api.Habits;
using HabitsApp.Api.Profiles;
using HabitsApp.Api.Recording;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HabitsApp.Api.Data.Configurations;

public sealed class ResultConfiguration : IEntityTypeConfiguration<Result>
{
    public void Configure(EntityTypeBuilder<Result> result)
    {
        result.ToTable("results");

        result.HasKey(r => r.Id).HasName("pk_results");
        result.Property(r => r.Id).HasColumnName("id").ValueGeneratedNever();
        result.Property(r => r.UserId).HasColumnName("user_id");
        result.Property(r => r.RootHabitId).HasColumnName("root_habit_id");
        result.Property(r => r.Date).HasColumnName("date");
        result.Property(r => r.Value).HasColumnName("value").HasColumnType("jsonb");
        result.Property(r => r.CreatedAt).HasColumnName("created_at");
        result.Property(r => r.UpdatedAt).HasColumnName("updated_at");
        result.Property(r => r.DeletedAt).HasColumnName("deleted_at");

        // Cleared days are invisible unless a query opts out (IgnoreQueryFilters), as when recording one again.
        result.HasQueryFilter(r => r.DeletedAt == null);

        // Foreign keys stay inside the habits schema; nothing is ever hard-deleted, so no cascades.
        result.HasOne<Profile>().WithMany().HasForeignKey(r => r.UserId)
            .HasConstraintName("fk_results_profiles_user_id").OnDelete(DeleteBehavior.Restrict);
        result.HasOne<Habit>().WithMany().HasForeignKey(r => r.RootHabitId)
            .HasConstraintName("fk_results_habits_root_habit_id").OnDelete(DeleteBehavior.Restrict);

        // One result per habit and day; it also serves as the root_habit_id foreign key's index.
        result.HasIndex(r => new { r.RootHabitId, r.Date }, "ux_results_root_habit_id_date_active")
            .IsUnique().HasFilter("deleted_at IS NULL");
        // The grid query (a user's results for the days shown); it also serves as the user_id foreign key's index.
        result.HasIndex(r => new { r.UserId, r.Date }, "ix_results_user_id_date");
    }
}
