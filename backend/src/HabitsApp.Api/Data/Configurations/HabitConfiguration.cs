using HabitsApp.Api.Habits;
using HabitsApp.Api.Profiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace HabitsApp.Api.Data.Configurations;

public sealed class HabitConfiguration : IEntityTypeConfiguration<Habit>
{
    public void Configure(EntityTypeBuilder<Habit> habit)
    {
        habit.ToTable("habits", table =>
            table.HasCheckConstraint("ck_habits_kind", $"kind IN ({SqlList(HabitRules.Kinds)})"));

        habit.HasKey(h => h.Id).HasName("pk_habits");
        habit.Property(h => h.Id).HasColumnName("id").ValueGeneratedNever();
        habit.Property(h => h.UserId).HasColumnName("user_id");
        habit.Property(h => h.RootId).HasColumnName("root_id");
        habit.Property(h => h.ParentId).HasColumnName("parent_id");
        habit.Property(h => h.Kind).HasColumnName("kind");
        habit.Property(h => h.Name).HasColumnName("name");
        habit.Property(h => h.Settings).HasColumnName("settings").HasColumnType("jsonb");
        habit.Property(h => h.CreatedAt).HasColumnName("created_at");
        habit.Property(h => h.SupersededAt).HasColumnName("superseded_at");
        habit.Property(h => h.DeletedAt).HasColumnName("deleted_at");

        // Deleted habits are invisible everywhere unless a query opts out (IgnoreQueryFilters).
        habit.HasQueryFilter(h => h.DeletedAt == null);

        // Foreign keys stay inside the habits schema; nothing is ever hard-deleted, so no cascades.
        habit.HasOne<Profile>().WithMany().HasForeignKey(h => h.UserId)
            .HasConstraintName("fk_habits_profiles_user_id").OnDelete(DeleteBehavior.Restrict);
        habit.HasOne<Habit>().WithMany().HasForeignKey(h => h.RootId)
            .HasConstraintName("fk_habits_habits_root_id").OnDelete(DeleteBehavior.Restrict);
        habit.HasOne<Habit>().WithMany().HasForeignKey(h => h.ParentId)
            .HasConstraintName("fk_habits_habits_parent_id").OnDelete(DeleteBehavior.Restrict);

        // Every foreign key is indexed; user_id leads the listing index (a user's habits, oldest first).
        habit.HasIndex(h => new { h.UserId, h.CreatedAt }, "ix_habits_user_id_created_at");
        habit.HasIndex(h => h.RootId, "ix_habits_root_id");
        habit.HasIndex(h => h.ParentId, "ix_habits_parent_id");

        // One current version per habit. Named indexes, so root_id can carry both this and the plain one.
        habit.HasIndex(h => h.RootId, "ux_habits_root_id_current").IsUnique().HasFilter("superseded_at IS NULL");
    }

    // 'a', 'b', 'c': the kinds are our own constants, so quoting them inline is safe.
    private static string SqlList(IEnumerable<string> values) => string.Join(", ", values.Select(v => $"'{v}'"));
}
