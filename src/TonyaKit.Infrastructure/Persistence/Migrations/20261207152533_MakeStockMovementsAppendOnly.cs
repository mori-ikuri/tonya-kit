using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MakeStockMovementsAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 受け払いの表も、監査の記録・保存した書類と同じく、DBの側で、書き換え・削除・表を空にすることを断る。
            // 在庫の数は、受け払いの合計といつも一致させる(受け払いを消すと、数の元が分からなくなる)。
            // 断る関数は、監査の記録のマイグレーション(AddAuditLogs)で作ったものを使う。
            // 在庫の行を TRUNCATE ... CASCADE で空にしようとしても、受け払いの表の TRUNCATE のトリガーが断る
            migrationBuilder.Sql(
                """
                CREATE TRIGGER stock_movements_append_only
                    BEFORE UPDATE OR DELETE ON stock_movements
                    FOR EACH ROW EXECUTE FUNCTION reject_append_only_change();
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER stock_movements_no_truncate
                    BEFORE TRUNCATE ON stock_movements
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER stock_movements_no_truncate ON stock_movements;");
            migrationBuilder.Sql("DROP TRIGGER stock_movements_append_only ON stock_movements;");
        }
    }
}
