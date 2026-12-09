using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerBillingAddress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "billing_address",
                table: "customers",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "billing_address",
                table: "customers");
        }
    }
}
