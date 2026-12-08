using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddShipmentLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 出荷に明細を足す(期1-2)。受注の明細ごとに、その出荷で出す数を持つ(分けて出荷するため)
            migrationBuilder.CreateTable(
                name: "shipment_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    sales_order_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    shipment_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_shipment_lines", x => x.id);
                    table.CheckConstraint("ck_shipment_lines_quantity", "quantity > 0");
                    table.ForeignKey(
                        name: "fk_shipment_lines_sales_order_lines_sales_order_line_id",
                        column: x => x.sales_order_line_id,
                        principalTable: "sales_order_lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_shipment_lines_shipments_shipment_id",
                        column: x => x.shipment_id,
                        principalTable: "shipments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_shipment_lines_sales_order_line_id",
                table: "shipment_lines",
                column: "sales_order_line_id");

            migrationBuilder.CreateIndex(
                name: "ix_shipment_lines_shipment_id_line_number",
                table: "shipment_lines",
                columns: new[] { "shipment_id", "line_number" },
                unique: true);

            // 今ある出荷(期1-1までのDB)に、明細を入れる(手で書いた所)。行の番号は、受注の明細の順に1から。
            // 主キーは、アプリと同じ版7のUUID(先頭の48ビットが、ミリ秒の時刻)にする。
            // - 出荷済み:期1-1では受注を1回で全部出荷したので、受注の明細の数量の全部
            //   (受注の明細の出荷済みの数は、AddAllocation で数量の全部にしてある)
            // - 出荷待ち:受注の明細の引当の数(AddAllocation で、古い受注から順に引き当ててある)
            migrationBuilder.Sql(
                """
                INSERT INTO shipment_lines (id, shipment_id, line_number, sales_order_line_id, quantity)
                SELECT
                    encode(set_bit(set_bit(overlay(uuid_send(gen_random_uuid())
                        placing substring(int8send(floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint) FROM 3)
                        FROM 1 FOR 6), 52, 1), 53, 1), 'hex')::uuid,
                    source.shipment_id,
                    row_number() OVER (PARTITION BY source.shipment_id ORDER BY source.line_number),
                    source.sales_order_line_id,
                    source.quantity
                FROM (
                    SELECT
                        shipment.id AS shipment_id,
                        line.line_number,
                        line.id AS sales_order_line_id,
                        CASE shipment.status WHEN 'Shipped' THEN line.quantity ELSE line.allocated_quantity END AS quantity
                    FROM shipments AS shipment
                    JOIN sales_order_lines AS line ON line.sales_order_id = shipment.sales_order_id
                    WHERE shipment.status = 'Shipped'
                        OR (shipment.status = 'Pending' AND line.allocated_quantity > 0)
                ) AS source;
                """);

            // 1つも引き当てられなかった受注の、出荷待ちの出荷は、出せる物が無いので取消にする(消さずに残す)。
            // その受注は、確定のまま受注残として待ち、在庫が増えて引き当て直したときに、新しい出荷待ちができる
            migrationBuilder.Sql(
                """
                UPDATE shipments
                SET status = 'Cancelled'
                WHERE status = 'Pending'
                    AND NOT EXISTS (SELECT 1 FROM shipment_lines WHERE shipment_lines.shipment_id = shipments.id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "shipment_lines");
        }
    }
}
