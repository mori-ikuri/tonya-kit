using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "customer_payment_number_seq");

            migrationBuilder.CreateTable(
                name: "customer_payments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_sequence = table.Column<int>(type: "integer", nullable: false),
                    received_on = table.Column<DateOnly>(type: "date", nullable: false),
                    received_amount = table.Column<decimal>(type: "numeric(12,0)", precision: 12, scale: 0, nullable: false),
                    carry_forward_used = table.Column<decimal>(type: "numeric(12,0)", precision: 12, scale: 0, nullable: false),
                    difference_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    difference_amount = table.Column<decimal>(type: "numeric(12,0)", precision: 12, scale: 0, nullable: false),
                    recorded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    recorded_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_payments", x => x.id);
                    table.CheckConstraint("ck_customer_payments_amounts", "received_amount >= 0 AND carry_forward_used >= 0 AND difference_amount >= 0 AND received_amount + carry_forward_used > 0 AND customer_sequence > 0");
                    table.CheckConstraint("ck_customer_payments_difference", "(difference_kind IS NULL AND difference_amount = 0) OR (difference_kind IS NOT NULL AND difference_kind IN ('Fee', 'Discount', 'CarryForward') AND difference_amount > 0)");
                    table.ForeignKey(
                        name: "fk_customer_payments_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "customer_payment_applications",
                columns: table => new
                {
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    amount = table.Column<decimal>(type: "numeric(12,0)", precision: 12, scale: 0, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_payment_applications", x => new { x.customer_payment_id, x.invoice_id });
                    table.CheckConstraint("ck_customer_payment_applications_amount", "amount > 0");
                    table.ForeignKey(
                        name: "fk_customer_payment_applications_customer_payments_customer_pa",
                        column: x => x.customer_payment_id,
                        principalTable: "customer_payments",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_customer_payment_applications_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_customer_payment_applications_invoice_id",
                table: "customer_payment_applications",
                column: "invoice_id");

            migrationBuilder.CreateIndex(
                name: "ix_customer_payments_customer_sequence",
                table: "customer_payments",
                columns: new[] { "customer_id", "customer_sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_payments_number",
                table: "customer_payments",
                column: "number",
                unique: true);

            // 入金と消込の行は、足すだけ(書き換え・削除・表を空にすることを、DBの側でも断る。守りの関数は、ほかの足すだけの表と同じ)
            foreach (var table in AppendOnlyTables)
            {
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_append_only
                        BEFORE UPDATE OR DELETE ON {table}
                        FOR EACH ROW EXECUTE FUNCTION reject_append_only_change();
                    """);
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_no_truncate
                        BEFORE TRUNCATE ON {table}
                        FOR EACH STATEMENT EXECUTE FUNCTION reject_append_only_change();
                    """);
            }
        }

        /// <summary>足すだけの表(行の書き換え・削除・表を空にすることを断る)。</summary>
        private static readonly string[] AppendOnlyTables = ["customer_payments", "customer_payment_applications"];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 表を消すと、表のトリガーも消える(足すだけの表の守りの関数は、ほかの表も使うので残す)
            migrationBuilder.DropTable(
                name: "customer_payment_applications");

            migrationBuilder.DropTable(
                name: "customer_payments");

            migrationBuilder.DropSequence(
                name: "customer_payment_number_seq");
        }
    }
}
