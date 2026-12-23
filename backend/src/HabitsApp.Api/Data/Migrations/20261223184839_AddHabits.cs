using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HabitsApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddHabits : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "habits",
                schema: "habits",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    root_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_id = table.Column<Guid>(type: "uuid", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    settings = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    superseded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_habits", x => x.id);
                    table.CheckConstraint("ck_habits_kind", "kind IN ('toggle', 'number', 'choice')");
                    table.ForeignKey(
                        name: "fk_habits_habits_parent_id",
                        column: x => x.parent_id,
                        principalSchema: "habits",
                        principalTable: "habits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_habits_habits_root_id",
                        column: x => x.root_id,
                        principalSchema: "habits",
                        principalTable: "habits",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_habits_profiles_user_id",
                        column: x => x.user_id,
                        principalSchema: "habits",
                        principalTable: "profiles",
                        principalColumn: "user_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_habits_parent_id",
                schema: "habits",
                table: "habits",
                column: "parent_id");

            migrationBuilder.CreateIndex(
                name: "ix_habits_root_id",
                schema: "habits",
                table: "habits",
                column: "root_id");

            migrationBuilder.CreateIndex(
                name: "ix_habits_user_id_created_at",
                schema: "habits",
                table: "habits",
                columns: new[] { "user_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ux_habits_root_id_current",
                schema: "habits",
                table: "habits",
                column: "root_id",
                unique: true,
                filter: "superseded_at IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "habits",
                schema: "habits");
        }
    }
}
