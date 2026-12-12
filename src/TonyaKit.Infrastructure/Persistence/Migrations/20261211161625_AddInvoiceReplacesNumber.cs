using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceReplacesNumber : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 出し直した請求書が、取り消した前の請求書の番号を写して持つ列(期1-4。1-3のレビューから。写しに載せる)。
            // 前からある出し直しの行は、埋めない(その写しにも載っていない。前の請求書は replaces_invoice_id で分かる)ので、空を許す。
            // 請求書の守りのトリガーは、取り消しのほかの書き換えを、列を名指しせずに断るので、この列にも効く
            migrationBuilder.AddColumn<string>(
                name: "replaces_invoice_number",
                table: "invoices",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "replaces_invoice_number",
                table: "invoices");
        }
    }
}
