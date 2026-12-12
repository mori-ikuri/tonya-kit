using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStoredDocumentReplaceReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 保存した書類の版が、差し替えの理由を持つ列(期1-4。差し替えは経理と管理者だけで、理由を1行書いてもらう)。
            // 版1は空。版2からは必ずあるが、その決まりは Domain で確かめ、DBの CHECK にはしない
            // (期1-4より前に差し替えた版は、理由が無い。前からある開発のDBでも、マイグレーションが止まらないように)。前からある行は埋めない。
            // 空を許す列を足すだけなので、行は書き換わらない。足すだけの表のトリガーは、列を名指しせずに行の書き換えを断るので、この列にも効く
            migrationBuilder.AddColumn<string>(
                name: "replace_reason",
                table: "stored_document_versions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "replace_reason",
                table: "stored_document_versions");
        }
    }
}
