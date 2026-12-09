using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeamTrack.Data;

#nullable disable

namespace TeamTrack.Migrations
{
    /// <summary>
    /// Per-user saved CSV export column selection. Hand-written (no Designer file) because the model
    /// snapshot is behind the schema, so a scaffolded migration would redo earlier changes.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261209000000_AddUserExportPreferences")]
    public partial class AddUserExportPreferences : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "user_export_preferences",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<int>(type: "integer", nullable: false),
                    key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    columns = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_export_preferences", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_user_export_preferences_user_id_key",
                table: "user_export_preferences",
                columns: new[] { "user_id", "key" },
                unique: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
            => migrationBuilder.DropTable(name: "user_export_preferences");
    }
}
