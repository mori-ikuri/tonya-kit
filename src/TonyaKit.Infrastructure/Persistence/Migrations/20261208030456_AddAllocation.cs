using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAllocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 受注の明細に、引当の数と出荷済みの数を足す(期1-2)。在庫の引当の数は、期1-1からある
            migrationBuilder.AddColumn<int>(
                name: "allocated_quantity",
                table: "sales_order_lines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "shipped_quantity",
                table: "sales_order_lines",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // 今ある受注(期1-1までのDB)を、期1-2の決まりに合わせる(手で書いた所):
            // 1. 出荷済みの受注は、期1-1では1回で全部出荷したので、明細の全部を出荷済みにする
            //    (期1-1の出荷では、在庫は動かしていない。在庫と売上は、さかのぼって作らない)
            migrationBuilder.Sql(
                """
                UPDATE sales_order_lines AS line
                SET shipped_quantity = line.quantity
                FROM sales_orders AS sales_order
                WHERE line.sales_order_id = sales_order.id AND sales_order.status = 'Shipped';
                """);

            // 2. 確定の受注は、アプリの引当と同じ決まりで引き当てる:古い受注から順に(受注日の順、同じ日なら Id の順)、
            //    明細の順に、在庫を倉庫のコードの順・棚のコードの順(アプリと同じ、文字コードの順)に使い、
            //    使える在庫の範囲で。足りない分は受注残になる
            migrationBuilder.Sql(
                """
                DO $$
                DECLARE
                    order_line record;
                    level record;
                    wanted integer;
                    taken integer;
                BEGIN
                    FOR order_line IN
                        SELECT line.id, line.product_id, line.quantity
                        FROM sales_order_lines AS line
                        JOIN sales_orders AS sales_order ON sales_order.id = line.sales_order_id
                        WHERE sales_order.status = 'Confirmed'
                        ORDER BY sales_order.order_date, sales_order.id, line.line_number
                    LOOP
                        wanted := order_line.quantity;
                        FOR level IN
                            SELECT stock.id, stock.quantity - stock.allocated_quantity AS available
                            FROM stock_levels AS stock
                            JOIN locations AS location ON location.id = stock.location_id
                            JOIN warehouses AS warehouse ON warehouse.id = stock.warehouse_id
                            WHERE stock.product_id = order_line.product_id
                            ORDER BY warehouse.code COLLATE "C", location.code COLLATE "C"
                        LOOP
                            EXIT WHEN wanted = 0;
                            taken := LEAST(wanted, level.available);
                            IF taken > 0 THEN
                                UPDATE stock_levels SET allocated_quantity = allocated_quantity + taken WHERE id = level.id;
                                UPDATE sales_order_lines SET allocated_quantity = allocated_quantity + taken WHERE id = order_line.id;
                                wanted := wanted - taken;
                            END IF;
                        END LOOP;
                    END LOOP;
                END $$;
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_stock_levels_allocated_quantity",
                table: "stock_levels",
                sql: "allocated_quantity >= 0 AND allocated_quantity <= quantity");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_order_lines_quantities",
                table: "sales_order_lines",
                sql: "allocated_quantity >= 0 AND shipped_quantity >= 0 AND allocated_quantity + shipped_quantity <= quantity");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stock_levels_allocated_quantity",
                table: "stock_levels");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_order_lines_quantities",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "allocated_quantity",
                table: "sales_order_lines");

            migrationBuilder.DropColumn(
                name: "shipped_quantity",
                table: "sales_order_lines");
        }
    }
}
