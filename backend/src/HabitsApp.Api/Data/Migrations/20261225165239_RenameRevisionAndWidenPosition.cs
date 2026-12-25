using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HabitsApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameRevisionAndWidenPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "version",
                schema: "habits",
                table: "schedules",
                newName: "revision");

            migrationBuilder.AlterColumn<int>(
                name: "position",
                schema: "habits",
                table: "schedules",
                type: "integer",
                nullable: false,
                oldClrType: typeof(short),
                oldType: "smallint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "revision",
                schema: "habits",
                table: "schedules",
                newName: "version");

            migrationBuilder.AlterColumn<short>(
                name: "position",
                schema: "habits",
                table: "schedules",
                type: "smallint",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer");
        }
    }
}
