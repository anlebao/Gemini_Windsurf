using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DropMembershipCustomerFKs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ConsentRecords_Customers_ApplicantCustomerId",
                table: "ConsentRecords");

            migrationBuilder.DropForeignKey(
                name: "FK_Members_Customers_MemberCustomerId",
                table: "Members");

            migrationBuilder.DropForeignKey(
                name: "FK_MembershipApplications_Customers_ApplicantCustomerId",
                table: "MembershipApplications");

            migrationBuilder.DropIndex(
                name: "IX_ConsentRecords_ApplicantCustomerId",
                table: "ConsentRecords");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_ConsentRecords_ApplicantCustomerId",
                table: "ConsentRecords",
                column: "ApplicantCustomerId");

            migrationBuilder.AddForeignKey(
                name: "FK_ConsentRecords_Customers_ApplicantCustomerId",
                table: "ConsentRecords",
                column: "ApplicantCustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Members_Customers_MemberCustomerId",
                table: "Members",
                column: "MemberCustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MembershipApplications_Customers_ApplicantCustomerId",
                table: "MembershipApplications",
                column: "ApplicantCustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
