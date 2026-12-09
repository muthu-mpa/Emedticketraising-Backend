using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeamTrack.Data;

#nullable disable

namespace TeamTrack.Migrations
{
    /// <summary>Audit trail of every create/update/delete. Hand-written (no Designer) like the other recent migrations.</summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261209020000_AddAuditLogs")]
    public partial class AddAuditLogs : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    user_id = table.Column<int>(type: "integer", nullable: true),
                    user_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    entity_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    entity_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    old_values = table.Column<string>(type: "text", nullable: true),
                    new_values = table.Column<string>(type: "text", nullable: true),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table => { table.PrimaryKey("PK_audit_logs", x => x.id); });

            migrationBuilder.CreateIndex(name: "IX_audit_logs_entity_type_entity_id", table: "audit_logs", columns: new[] { "entity_type", "entity_id" });
            migrationBuilder.CreateIndex(name: "IX_audit_logs_user_id", table: "audit_logs", column: "user_id");
            migrationBuilder.CreateIndex(name: "IX_audit_logs_timestamp", table: "audit_logs", column: "timestamp");
        }

        protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.DropTable(name: "audit_logs");
    }
}
