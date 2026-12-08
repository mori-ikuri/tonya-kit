using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InsertStatutoryTaxRates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 税率の表の2行(標準10%・軽減8%。どちらも 2019-10-01 から)を入れる。
            // 法で決まった値なので、見本データではなく、どの環境(本番も)のDBにも、ここで入れる。
            // 見本データで税率を入れていたときに作った開発のDBには、同じ区分・同じ開始日の行が、もうある。
            // その行は、そのまま残す(ON CONFLICT DO NOTHING。区分と開始日の一意の索引で見分ける)
            migrationBuilder.Sql(
                """
                INSERT INTO tax_rates (id, tax_category, effective_from, percent)
                VALUES
                    ('01a25116-f94a-7aeb-b9a5-c55d2a306bdc', 'Standard', DATE '2019-10-01', 10),
                    ('01a25116-f94b-74a1-84b4-0cee5b65ddad', 'Reduced', DATE '2019-10-01', 8)
                ON CONFLICT (tax_category, effective_from) DO NOTHING;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // このマイグレーションが入れた行だけを消す(見本データで入れていた行は、残す)
            migrationBuilder.Sql(
                """
                DELETE FROM tax_rates
                WHERE id IN ('01a25116-f94a-7aeb-b9a5-c55d2a306bdc', '01a25116-f94b-74a1-84b4-0cee5b65ddad');
                """);
        }
    }
}
