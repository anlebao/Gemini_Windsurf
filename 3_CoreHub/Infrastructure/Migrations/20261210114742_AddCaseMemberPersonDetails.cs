using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCaseMemberPersonDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "City",
                table: "BusinessRegistrationCaseMembers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DateOfBirth",
                table: "BusinessRegistrationCaseMembers",
                type: "timestamp without time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "BusinessRegistrationCaseMembers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Gender",
                table: "BusinessRegistrationCaseMembers",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Phone",
                table: "BusinessRegistrationCaseMembers",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Ward",
                table: "BusinessRegistrationCaseMembers",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "City",
                table: "BusinessRegistrationCaseMembers");

            migrationBuilder.DropColumn(
                name: "DateOfBirth",
                table: "BusinessRegistrationCaseMembers");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "BusinessRegistrationCaseMembers");

            migrationBuilder.DropColumn(
                name: "Gender",
                table: "BusinessRegistrationCaseMembers");

            migrationBuilder.DropColumn(
                name: "Phone",
                table: "BusinessRegistrationCaseMembers");

            migrationBuilder.DropColumn(
                name: "Ward",
                table: "BusinessRegistrationCaseMembers");
        }
    }
}
