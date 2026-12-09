using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSaleKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 売上に、種類(出荷・返品・赤・黒)と、元の売上を足す。返品・赤・黒は出荷を指さないので、出荷は空にできる形にする
            migrationBuilder.AlterColumn<Guid>(
                name: "shipment_id",
                table: "sales",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            // いままでの売上は、どれも出荷で立った売上。既定の値で入れてから、既定の値を外す(モデルには既定の値が無い)
            migrationBuilder.AddColumn<string>(
                name: "kind",
                table: "sales",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Shipment");
            migrationBuilder.Sql("ALTER TABLE sales ALTER COLUMN kind DROP DEFAULT;");

            migrationBuilder.AddColumn<Guid>(
                name: "original_sale_id",
                table: "sales",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "original_line_id",
                table: "sale_lines",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_sales_original_sale_id",
                table: "sales",
                column: "original_sale_id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_sales_kind_links",
                table: "sales",
                sql: "(kind = 'Shipment' AND shipment_id IS NOT NULL AND original_sale_id IS NULL) OR (kind <> 'Shipment' AND shipment_id IS NULL AND original_sale_id IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "fk_sales_sales_original_sale_id",
                table: "sales",
                column: "original_sale_id",
                principalTable: "sales",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            // 売上と明細の表も、監査の記録・受け払いと同じく、DBの側で、書き換え・削除・表を空にすることを断る。
            // 直すときは、返品か赤黒で、新しい売上を足す(請求書は、発行した時の売上を指し続ける)。
            // 断る関数は、監査の記録のマイグレーション(AddAuditLogs)で作ったものを使う
            foreach (var table in new[] { "sales", "sale_lines" })
            {
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_append_only
                        BEFORE UPDATE OR DELETE ON {table}
                        FOR EACH ROW EXECUTE FUNCTION reject_append_only_change();
                    """);
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_no_truncate
                        BEFORE TRUNCATE ON {table}
                        FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in new[] { "sales", "sale_lines" })
            {
                migrationBuilder.Sql($"DROP TRIGGER {table}_no_truncate ON {table};");
                migrationBuilder.Sql($"DROP TRIGGER {table}_append_only ON {table};");
            }

            migrationBuilder.DropForeignKey(
                name: "fk_sales_sales_original_sale_id",
                table: "sales");

            migrationBuilder.DropIndex(
                name: "ix_sales_original_sale_id",
                table: "sales");

            migrationBuilder.DropCheckConstraint(
                name: "ck_sales_kind_links",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "kind",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "original_sale_id",
                table: "sales");

            migrationBuilder.DropColumn(
                name: "original_line_id",
                table: "sale_lines");

            migrationBuilder.AlterColumn<Guid>(
                name: "shipment_id",
                table: "sales",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
