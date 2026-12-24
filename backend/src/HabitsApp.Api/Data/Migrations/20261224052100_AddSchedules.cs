using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HabitsApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSchedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "schedules",
                schema: "habits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    position = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedules", x => x.id);
                    table.ForeignKey(
                        name: "fk_schedules_profiles_user_id",
                        column: x => x.user_id,
                        principalSchema: "habits",
                        principalTable: "profiles",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "schedule_versions",
                schema: "habits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false),
                    effective_from = table.Column<DateOnly>(type: "date", nullable: false),
                    cycle_length_days = table.Column<short>(type: "smallint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedule_versions", x => x.id);
                    table.CheckConstraint("ck_schedule_versions_cycle_length_days", "cycle_length_days BETWEEN 1 AND 366");
                    table.ForeignKey(
                        name: "fk_schedule_versions_schedule_versions_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "habits",
                        principalTable: "schedule_versions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_schedule_versions_schedules_schedule_id",
                        column: x => x.schedule_id,
                        principalSchema: "habits",
                        principalTable: "schedules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_schedule_versions_parent_id",
                schema: "habits",
                table: "schedule_versions",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ux_schedule_versions_schedule_id_effective_from",
                schema: "habits",
                table: "schedule_versions",
                columns: new[] { "schedule_id", "effective_from" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_schedules_user_id",
                schema: "habits",
                table: "schedules",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ux_schedules_user_id_position_active",
                schema: "habits",
                table: "schedules",
                columns: new[] { "user_id", "position" },
                unique: true,
                filter: "deleted_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "schedule_versions",
                schema: "habits");

            migrationBuilder.DropTable(
                name: "schedules",
                schema: "habits");
        }
    }
}
