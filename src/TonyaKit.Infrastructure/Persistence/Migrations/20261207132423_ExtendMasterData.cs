using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExtendMasterData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 今ある商品と得意先(期0のDB)の行には、決まりに合う、ふつうの値を入れる(手で書き換えた所):
            // 入数1・締め請求・末日締め・翌月の末日に回収。末日は 31 で持つ(DayOfMonth)
            migrationBuilder.AddColumn<int>(
                name: "units_per_case",
                table: "products",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "billing_method",
                table: "customers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Closing");

            migrationBuilder.AddColumn<int>(
                name: "closing_day",
                table: "customers",
                type: "integer",
                nullable: true);

            // 締日は、都度請求の得意先では空なので、列の既定の値にはせず、今ある行にだけ入れる
            migrationBuilder.Sql("UPDATE customers SET closing_day = 31;");

            migrationBuilder.AddColumn<int>(
                name: "collection_day",
                table: "customers",
                type: "integer",
                nullable: false,
                defaultValue: 31);

            migrationBuilder.AddColumn<int>(
                name: "collection_months_after",
                table: "customers",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "customer_prices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_prices", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_prices_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_prices_products_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ship_tos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ship_tos", x => x.id);
                    table.ForeignKey(
                        name: "fk_ship_tos_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_customer_prices_customer_id_product_id",
                table: "customer_prices",
                columns: new[] { "customer_id", "product_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_prices_product_id",
                table: "customer_prices",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_ship_tos_customer_id",
                table: "ship_tos",
                column: "customer_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "customer_prices");

            migrationBuilder.DropTable(
                name: "ship_tos");

            migrationBuilder.DropColumn(
                name: "units_per_case",
                table: "products");

            migrationBuilder.DropColumn(
                name: "billing_method",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "closing_day",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "collection_day",
                table: "customers");

            migrationBuilder.DropColumn(
                name: "collection_months_after",
                table: "customers");
        }
    }
}
