using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace HabitsApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameShowToDisplayType : Migration
    {
        // Data only: the habit setting "show" is now "displayType" in the settings stored for number and
        // choice habits (toggles never had it). Each object keeps its other keys untouched.
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE habits.habits
                SET settings = (settings - 'show') || jsonb_build_object('displayType', settings -> 'show')
                WHERE settings ? 'show';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                UPDATE habits.habits
                SET settings = (settings - 'displayType') || jsonb_build_object('show', settings -> 'displayType')
                WHERE settings ? 'displayType';
                """);
        }
    }
}
