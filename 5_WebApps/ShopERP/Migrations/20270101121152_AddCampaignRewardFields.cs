using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.ShopERP.Migrations
{
    /// <inheritdoc />
    public partial class AddCampaignRewardFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // NOTE (CRM-4): scaffold also wanted DropTable for CredentialIssuers /
            // CredentialPresentations / CustomerCredential* / PartnerNetwork* — those are
            // EF-ignored in ShopERPDbContext but were deliberately created by
            // 20261227024625_SyncSchema_AddMustChangePassword (schema drift sync).
            // They are intentionally NOT dropped here.

            migrationBuilder.AddColumn<Guid>(
                name: "PromoCampaignId",
                table: "RedemptionRecords",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "RedemptionRecords",
                type: "TEXT",
                maxLength: 20,
                nullable: false,
                defaultValue: "Customer");

            migrationBuilder.AddColumn<Guid>(
                name: "RewardCatalogItemId",
                table: "PromoCampaigns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RewardPoints",
                table: "PromoCampaigns",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RewardType",
                table: "PromoCampaigns",
                type: "TEXT",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "VoucherId",
                table: "PromoCampaignRecipients",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PromoCampaignId",
                table: "RedemptionRecords");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "RedemptionRecords");

            migrationBuilder.DropColumn(
                name: "RewardCatalogItemId",
                table: "PromoCampaigns");

            migrationBuilder.DropColumn(
                name: "RewardPoints",
                table: "PromoCampaigns");

            migrationBuilder.DropColumn(
                name: "RewardType",
                table: "PromoCampaigns");

            migrationBuilder.DropColumn(
                name: "VoucherId",
                table: "PromoCampaignRecipients");
        }
    }
}
