using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddReceivableVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 売掛の版の行(得意先ごとに1行)。入金の登録と、請求書の取り消し・出し直しが、同じ作業のまとまりで進める。
            // 行は、ここでは入れない(その得意先で、はじめて要るときに、作業のまとまりが足す)。
            // 進めるたびに書き換える表なので、足すだけの表の守り(トリガー)は付けない
            migrationBuilder.CreateTable(
                name: "receivable_versions",
                columns: table => new
                {
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_receivable_versions", x => x.customer_id);
                    table.ForeignKey(
                        name: "fk_receivable_versions_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 行があっても消せる(数に意味は無く、当て直せば、次に要るときに足される)
            migrationBuilder.DropTable(
                name: "receivable_versions");
        }
    }
}
