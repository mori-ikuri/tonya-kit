using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoiceCopy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 請求書の写し(書類の保存に入れた書類)を指す列。写しは発行と同じ作業のまとまりで付けるが、
            // この列より前に出した請求書(期1-3の手順8のあいだ。開発の環境だけ)には写しが無いので、空を許す。
            // 請求書の守りのトリガーは、取り消しのほかの書き換えを、列を名指しせずに断るので、この列にも効く
            migrationBuilder.AddColumn<Guid>(
                name: "copy_document_id",
                table: "invoices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_copy_document_id",
                table: "invoices",
                column: "copy_document_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_invoices_stored_documents_copy_document_id",
                table: "invoices",
                column: "copy_document_id",
                principalTable: "stored_documents",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_invoices_stored_documents_copy_document_id",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "ix_invoices_copy_document_id",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "copy_document_id",
                table: "invoices");
        }
    }
}
