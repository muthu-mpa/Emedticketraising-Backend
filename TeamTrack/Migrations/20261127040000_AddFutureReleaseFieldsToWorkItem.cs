using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeamTrack.Data;

#nullable disable

namespace TeamTrack.Migrations
{
    /// <summary>
    /// Adds the optional reason / target release saved when a work item is moved to future_release.
    /// Hand-written (no Designer file) because the model snapshot is already behind the Oct 2026 hierarchy
    /// restructure, so a scaffolded migration would try to redo that. Existing rows are untouched.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261127040000_AddFutureReleaseFieldsToWorkItem")]
    public partial class AddFutureReleaseFieldsToWorkItem : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "future_release_reason",
                table: "work_items",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "target_release",
                table: "work_items",
                type: "text",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "future_release_reason", table: "work_items");
            migrationBuilder.DropColumn(name: "target_release", table: "work_items");
        }
    }
}
