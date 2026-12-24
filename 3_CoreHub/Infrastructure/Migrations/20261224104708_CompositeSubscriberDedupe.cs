using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CompositeSubscriberDedupe : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_ProcessedSyncEvents",
                table: "ProcessedSyncEvents");

            migrationBuilder.AddColumn<string>(
                name: "Subscriber",
                table: "ProcessedSyncEvents",
                type: "character varying(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProcessedSyncEvents",
                table: "ProcessedSyncEvents",
                columns: new[] { "EventId", "Subscriber" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropPrimaryKey(
                name: "PK_ProcessedSyncEvents",
                table: "ProcessedSyncEvents");

            migrationBuilder.DropColumn(
                name: "Subscriber",
                table: "ProcessedSyncEvents");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProcessedSyncEvents",
                table: "ProcessedSyncEvents",
                column: "EventId");
        }
    }
}
