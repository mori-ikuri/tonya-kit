using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MakeInvoiceCopyRequired : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 請求書の写しの列を必須にする(期1-4。1-3のレビューから)。main で出した請求書には、どれも写しがあり、空の行は無い。
            // 既定の値は持たせない(写しを付け忘れた請求書を、既定の値で通さないため)。
            // 空の行が残るDB(期1-3の手順8のあいだに、開発の環境で出した請求書)では、ここで止まる(DBを作り直す)
            migrationBuilder.AlterColumn<Guid>(
                name: "copy_document_id",
                table: "invoices",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "copy_document_id",
                table: "invoices",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");
        }
    }
}
