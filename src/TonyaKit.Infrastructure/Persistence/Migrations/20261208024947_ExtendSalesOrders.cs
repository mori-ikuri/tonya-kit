using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ExtendSalesOrders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 受注に、希望の納期と納品先を足す(期1-2)。どちらも空を許す。
            // 今ある受注(期1-1までのDB)は、どちらも空のまま(納品先を推し量って入れない)。
            // 納品先は、これから確定する受注には要る(Domain の SalesOrder.Confirm が確かめる)
            migrationBuilder.AddColumn<DateOnly>(
                name: "requested_delivery_date",
                table: "sales_orders",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ship_to_id",
                table: "sales_orders",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sales_orders_ship_to_id",
                table: "sales_orders",
                column: "ship_to_id");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_orders_ship_tos_ship_to_id",
                table: "sales_orders",
                column: "ship_to_id",
                principalTable: "ship_tos",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_sales_orders_ship_tos_ship_to_id",
                table: "sales_orders");

            migrationBuilder.DropIndex(
                name: "ix_sales_orders_ship_to_id",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "requested_delivery_date",
                table: "sales_orders");

            migrationBuilder.DropColumn(
                name: "ship_to_id",
                table: "sales_orders");
        }
    }
}
