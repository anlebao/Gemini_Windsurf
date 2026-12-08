using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CoopDistributionApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovedAt",
                table: "CoopDistributionRuns",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ApprovedByUserId",
                table: "CoopDistributionRuns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidAt",
                table: "CoopDistributionRuns",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PaidByUserId",
                table: "CoopDistributionRuns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayoutJournalEntryId",
                table: "CoopDistributionRuns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayoutVoucherNumber",
                table: "CoopDistributionRuns",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "NetAmount",
                table: "CoopDistributionDetails",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "WithheldAmount",
                table: "CoopDistributionDetails",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            // Backfill: details cũ chưa khấu trừ → net = total
            migrationBuilder.Sql(
                "UPDATE \"CoopDistributionDetails\" SET \"NetAmount\" = \"TotalAmount\" WHERE \"WithheldAmount\" = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "CoopDistributionRuns");

            migrationBuilder.DropColumn(
                name: "ApprovedByUserId",
                table: "CoopDistributionRuns");

            migrationBuilder.DropColumn(
                name: "PaidAt",
                table: "CoopDistributionRuns");

            migrationBuilder.DropColumn(
                name: "PaidByUserId",
                table: "CoopDistributionRuns");

            migrationBuilder.DropColumn(
                name: "PayoutJournalEntryId",
                table: "CoopDistributionRuns");

            migrationBuilder.DropColumn(
                name: "PayoutVoucherNumber",
                table: "CoopDistributionRuns");

            migrationBuilder.DropColumn(
                name: "NetAmount",
                table: "CoopDistributionDetails");

            migrationBuilder.DropColumn(
                name: "WithheldAmount",
                table: "CoopDistributionDetails");
        }
    }
}
