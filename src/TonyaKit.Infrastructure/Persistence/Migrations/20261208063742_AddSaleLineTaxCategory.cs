using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleLineTaxCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 売上の明細に、税率の区分(標準・軽減)を足す(期1-2)。売上を立てるときに、その時の商品の区分を写す。
            // 今ある売上の明細(期1-2で立てたもの)には、商品の今の区分を入れる(手で書いた所)。入れてから、空を許さない形にする
            migrationBuilder.AddColumn<string>(
                name: "tax_category",
                table: "sale_lines",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.Sql(
                """
                UPDATE sale_lines AS line
                SET tax_category = product.tax_category
                FROM products AS product
                WHERE line.product_id = product.id;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "tax_category",
                table: "sale_lines",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "tax_category",
                table: "sale_lines");
        }
    }
}
