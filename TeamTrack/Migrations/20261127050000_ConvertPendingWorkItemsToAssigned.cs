using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TeamTrack.Data;

#nullable disable

namespace TeamTrack.Migrations
{
    /// <summary>
    /// The UI has no "pending" status and shows those items as Assigned, so store them as assigned.
    /// Data only, no schema change. Down is a no-op: the old pending rows can't be told apart afterwards.
    /// </summary>
    [DbContext(typeof(AppDbContext))]
    [Migration("20261127050000_ConvertPendingWorkItemsToAssigned")]
    public partial class ConvertPendingWorkItemsToAssigned : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql("UPDATE work_items SET status = 'assigned' WHERE status = 'pending';");

        protected override void Down(MigrationBuilder migrationBuilder) { }
    }
}
