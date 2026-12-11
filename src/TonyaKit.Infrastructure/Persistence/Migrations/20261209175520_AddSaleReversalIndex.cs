using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleReversalIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1つの売上は、1回だけ赤黒で直せる(元の売上ごとに、赤は1つだけ)。もう一度直すときは、黒を直す
            migrationBuilder.CreateIndex(
                name: "ix_sales_reversal_of_original",
                table: "sales",
                column: "original_sale_id",
                unique: true,
                filter: "kind = 'Reversal'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_sales_reversal_of_original",
                table: "sales");
        }
    }
}
