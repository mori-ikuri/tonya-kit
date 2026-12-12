using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RequireStoredDocumentReplaceReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 差し替えの理由を、DBの側でも守る(期1-4。確かめ役の指摘から):版1には無く、版2からは必ずある(空の文字も断る)。
            // 前のマイグレーション AddStoredDocumentReplaceReason は「期1-4より前に差し替えた版は、理由が無い」として CHECK にしなかったが、
            // 期1-4より前に差し替えを呼ぶ所は無く(DBつきのテストの、使い捨てのDBだけ)、理由の無い版2を持つDBは無い。
            // 足すだけの表なので、足すときに確かめれば、あとから崩れない。理由の無い版2が残るDBでは、ここで止まる(DBを作り直す)。
            // 手で SQL を打ったDBのほか、差し替えたあとに AddStoredDocumentReplaceReason より前まで戻した(Down で理由の列を消した)DB も、
            // 上げ直すと版2の理由が空のまま残るので、ここで止まる(足すだけの表なので、理由を埋め直すこともできない)
            migrationBuilder.AddCheckConstraint(
                name: "ck_stored_document_versions_replace_reason",
                table: "stored_document_versions",
                sql: "(version = 1 AND replace_reason IS NULL) OR (version > 1 AND replace_reason IS NOT NULL AND replace_reason <> '')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_stored_document_versions_replace_reason",
                table: "stored_document_versions");
        }
    }
}
