using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStoredDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "stored_documents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    document_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stored_documents", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "stored_document_versions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    stored_document_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    transaction_date = table.Column<DateOnly>(type: "date", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,0)", precision: 12, scale: 0, nullable: false),
                    counterparty_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    stored_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stored_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    stored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_stored_document_versions", x => x.id);
                    table.ForeignKey(
                        name: "fk_stored_document_versions_stored_documents_stored_document_id",
                        column: x => x.stored_document_id,
                        principalTable: "stored_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_stored_document_versions_amount",
                table: "stored_document_versions",
                column: "amount");

            migrationBuilder.CreateIndex(
                name: "ix_stored_document_versions_stored_document_id_version",
                table: "stored_document_versions",
                columns: new[] { "stored_document_id", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_stored_document_versions_transaction_date",
                table: "stored_document_versions",
                column: "transaction_date");

            // 保存した書類と版は、足すだけの表。DBに直接つないでも、行の書き換え・削除・表を空にすることを断る。
            // 関数 reject_append_only_change は、マイグレーション AddAuditLogs で作ったもの
            migrationBuilder.Sql(
                """
                CREATE TRIGGER stored_documents_append_only
                    BEFORE UPDATE OR DELETE ON stored_documents
                    FOR EACH ROW EXECUTE FUNCTION reject_append_only_change();
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER stored_documents_no_truncate
                    BEFORE TRUNCATE ON stored_documents
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER stored_document_versions_append_only
                    BEFORE UPDATE OR DELETE ON stored_document_versions
                    FOR EACH ROW EXECUTE FUNCTION reject_append_only_change();
                """);
            migrationBuilder.Sql(
                """
                CREATE TRIGGER stored_document_versions_no_truncate
                    BEFORE TRUNCATE ON stored_document_versions
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 表を消すと、表のトリガーも消える。関数は、監査の記録の表が使うので残す
            migrationBuilder.DropTable(
                name: "stored_document_versions");

            migrationBuilder.DropTable(
                name: "stored_documents");
        }
    }
}
