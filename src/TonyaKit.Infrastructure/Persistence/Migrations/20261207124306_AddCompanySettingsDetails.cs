using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanySettingsDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "company_settings",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "phone",
                table: "company_settings",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "registration_number",
                table: "company_settings",
                type: "character varying(14)",
                maxLength: 14,
                nullable: true);

            // すでにある会社の設定(期0のDB)は、端数処理の既定の「切り捨て」にする
            migrationBuilder.AddColumn<string>(
                name: "rounding_mode",
                table: "company_settings",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Floor");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "address",
                table: "company_settings");

            migrationBuilder.DropColumn(
                name: "phone",
                table: "company_settings");

            migrationBuilder.DropColumn(
                name: "registration_number",
                table: "company_settings");

            migrationBuilder.DropColumn(
                name: "rounding_mode",
                table: "company_settings");
        }
    }
}
