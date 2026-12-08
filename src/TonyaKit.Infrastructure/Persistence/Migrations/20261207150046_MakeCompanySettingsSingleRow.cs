using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MakeCompanySettingsSingleRow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 会社の設定を、DBの側でも1行だけにする。どの行でも同じ値(true)の上に一意の索引を置くと、2行目が入らない。
            // まだ会社の設定が無いときに、2人が同じ時に初めて保存すると、あとの人の保存を、この索引が断る
            // (アプリは「ぶつかった」にする)。名前は CompanySettingsConfiguration.SingleRowIndexName と同じにする
            migrationBuilder.Sql("CREATE UNIQUE INDEX ix_company_settings_single_row ON company_settings ((true));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX ix_company_settings_single_row;");
        }
    }
}
