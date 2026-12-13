using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VanAn.CoreHub.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DocumentTemplateLegalFormScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Scope",
                table: "DocumentTemplates",
                type: "integer",
                nullable: false,
                defaultValue: 63); // LegalFormScope.All — rows cũ tạm áp mọi loại hình, seed EnsureSeeded backfill theo Spec.Scope
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Scope",
                table: "DocumentTemplates");
        }
    }
}
