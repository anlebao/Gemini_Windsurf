using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AlterIdentityDocsDedupIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UX_CustomerIdentityDocuments_Customer_Sha256",
                table: "CustomerIdentityDocuments");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerIdentityDocuments_Customer_Sha256",
                table: "CustomerIdentityDocuments",
                columns: new[] { "CustomerId", "Sha256" },
                filter: "\"Sha256\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CustomerIdentityDocuments_Customer_Sha256",
                table: "CustomerIdentityDocuments");

            migrationBuilder.CreateIndex(
                name: "UX_CustomerIdentityDocuments_Customer_Sha256",
                table: "CustomerIdentityDocuments",
                columns: new[] { "CustomerId", "Sha256" },
                unique: true,
                filter: "\"Sha256\" IS NOT NULL");
        }
    }
}
