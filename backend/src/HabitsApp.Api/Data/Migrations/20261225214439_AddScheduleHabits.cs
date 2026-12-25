using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HabitsApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddScheduleHabits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "habits_x_schedules",
                schema: "habits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_version_id = table.Column<Guid>(type: "uuid", nullable: false),
                    root_habit_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    removed_days = table.Column<short[]>(type: "smallint[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_habits_x_schedules", x => x.id);
                    table.ForeignKey(
                        name: "fk_habits_x_schedules_habits_root_habit_id",
                        column: x => x.root_habit_id,
                        principalSchema: "habits",
                        principalTable: "habits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_habits_x_schedules_schedule_versions_schedule_version_id",
                        column: x => x.schedule_version_id,
                        principalSchema: "habits",
                        principalTable: "schedule_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_habits_x_schedules_root_habit_id",
                schema: "habits",
                table: "habits_x_schedules",
                column: "root_habit_id");

            migrationBuilder.CreateIndex(
                name: "ux_habits_x_schedules_version_habit_active",
                schema: "habits",
                table: "habits_x_schedules",
                columns: new[] { "schedule_version_id", "root_habit_id" },
                unique: true,
                filter: "deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "habits_x_schedules",
                schema: "habits");
        }
    }
}
