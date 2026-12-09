using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeamTrack.Data;

#nullable disable

namespace TeamTrack.Migrations
{
    /// <summary>
    /// Records who created each product. Hand-written (no Designer file) for the same reason as
    /// AddUserExportPreferences: the model snapshot is behind the schema. Existing products stay NULL.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261209010000_AddCreatedByToProduct")]
    public partial class AddCreatedByToProduct : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "created_by_user_id",
                table: "products",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_products_created_by_user_id",
                table: "products",
                column: "created_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_products_users_created_by_user_id",
                table: "products",
                column: "created_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(name: "FK_products_users_created_by_user_id", table: "products");
            migrationBuilder.DropIndex(name: "IX_products_created_by_user_id", table: "products");
            migrationBuilder.DropColumn(name: "created_by_user_id", table: "products");
        }
    }
}
