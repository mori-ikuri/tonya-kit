using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "invoice_number_counters",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false),
                    last_serial = table.Column<long>(type: "bigint", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_number_counters", x => x.id);
                    table.CheckConstraint("ck_invoice_number_counters_single_row", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "invoices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    billing_method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issue_date = table.Column<DateOnly>(type: "date", nullable: false),
                    closing_date = table.Column<DateOnly>(type: "date", nullable: true),
                    period_start = table.Column<DateOnly>(type: "date", nullable: true),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    issuer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    issuer_address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    issuer_phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    registration_number = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    customer_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    billing_address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    rounding_mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    replaces_invoice_id = table.Column<Guid>(type: "uuid", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoices", x => x.id);
                    table.CheckConstraint("ck_invoices_cancelled", "(status = 'Issued' AND cancelled_at IS NULL) OR (status = 'Cancelled' AND cancelled_at IS NOT NULL)");
                    table.CheckConstraint("ck_invoices_period", "(billing_method = 'Closing' AND closing_date IS NOT NULL AND period_start IS NOT NULL) OR (billing_method = 'PerSale' AND closing_date IS NULL AND period_start IS NULL)");
                    table.ForeignKey(
                        name: "fk_invoices_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_invoices_invoices_replaces_invoice_id",
                        column: x => x.replaces_invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_number = table.Column<int>(type: "integer", nullable: false),
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sale_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sale_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    sales_date = table.Column<DateOnly>(type: "date", nullable: false),
                    original_sale_number = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    original_sales_date = table.Column<DateOnly>(type: "date", nullable: true),
                    product_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    product_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    quantity = table.Column<int>(type: "integer", nullable: false),
                    unit_price = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    amount = table.Column<decimal>(type: "numeric(20,0)", precision: 20, scale: 0, nullable: false),
                    tax_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tax_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoice_lines_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_invoice_lines_sales_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_sales",
                columns: table => new
                {
                    sale_id = table.Column<Guid>(type: "uuid", nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_cancelled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_sales", x => new { x.invoice_id, x.sale_id });
                    table.ForeignKey(
                        name: "fk_invoice_sales_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_invoice_sales_sales_sale_id",
                        column: x => x.sale_id,
                        principalTable: "sales",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_tax_summaries",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tax_category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    tax_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    taxable_amount = table.Column<decimal>(type: "numeric(20,0)", precision: 20, scale: 0, nullable: false),
                    tax_amount = table.Column<decimal>(type: "numeric(20,0)", precision: 20, scale: 0, nullable: false),
                    invoice_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_invoice_tax_summaries", x => x.id);
                    table.ForeignKey(
                        name: "fk_invoice_tax_summaries_invoices_invoice_id",
                        column: x => x.invoice_id,
                        principalTable: "invoices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_invoice_lines_invoice_id_line_number",
                table: "invoice_lines",
                columns: new[] { "invoice_id", "line_number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoice_lines_sale_id",
                table: "invoice_lines",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_sales_active_sale",
                table: "invoice_sales",
                column: "sale_id",
                unique: true,
                filter: "NOT is_cancelled");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_sales_sale_id",
                table: "invoice_sales",
                column: "sale_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoice_tax_summaries_invoice_id_tax_category_tax_percent",
                table: "invoice_tax_summaries",
                columns: new[] { "invoice_id", "tax_category", "tax_percent" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_customer_id",
                table: "invoices",
                column: "customer_id");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_issued_closing",
                table: "invoices",
                columns: new[] { "customer_id", "closing_date" },
                unique: true,
                filter: "status = 'Issued' AND billing_method = 'Closing'");

            migrationBuilder.CreateIndex(
                name: "ix_invoices_number",
                table: "invoices",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_invoices_replaces_invoice_id",
                table: "invoices",
                column: "replaces_invoice_id");

            // 請求書の番号の行(1行だけ)。請求書の番号は欠番を作らないので、シーケンスではなく、この行を発行と同じ作業のまとまりで進める
            migrationBuilder.Sql("INSERT INTO invoice_number_counters (id, last_serial) VALUES (1, 0);");

            // 請求書の行と、税率ごとの合計は、足すだけ(書き換え・削除・表を空にすることを、DBの側でも断る)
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

            // 発行した請求書は、取り消す(状態を取消にして、取り消した時刻を入れる)ほかは、書き換えも削除もできない
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_invoice_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF OLD.status = 'Issued' AND NEW.status = 'Cancelled'
                            AND (to_jsonb(NEW) - 'status' - 'cancelled_at') = (to_jsonb(OLD) - 'status' - 'cancelled_at') THEN
                            RETURN NEW;
                        END IF;
                    END IF;
                    RAISE EXCEPTION '発行した請求書は、取り消すほかは、書き換えと削除(%)ができません。', TG_OP;
                END;
                $$;
                """);

            // 請求書に入れた売上は、請求書を取り消すときに、取り消しの印を付けるだけ(印は外せない)
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_invoice_sale_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF NOT OLD.is_cancelled AND NEW.is_cancelled
                            AND NEW.invoice_id = OLD.invoice_id AND NEW.sale_id = OLD.sale_id THEN
                            RETURN NEW;
                        END IF;
                    END IF;
                    RAISE EXCEPTION '請求書に入れた売上は、取り消しの印を付けるほかは、書き換えと削除(%)ができません。', TG_OP;
                END;
                $$;
                """);

            // 請求書の番号の行は、進めるだけ(戻すと、同じ番号が出る。消すと、番号が採れなくなる)
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_invoice_number_change() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    IF TG_OP = 'UPDATE' THEN
                        IF NEW.id = OLD.id AND NEW.last_serial > OLD.last_serial THEN
                            RETURN NEW;
                        END IF;
                    END IF;
                    RAISE EXCEPTION '請求書の番号の行は、進めるほかは、書き換えと削除(%)ができません。', TG_OP;
                END;
                $$;
                """);

            foreach (var (table, function) in GuardedTables)
            {
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_guard
                        BEFORE UPDATE OR DELETE ON {table}
                        FOR EACH ROW EXECUTE FUNCTION {function}();
                    """);
                migrationBuilder.Sql(
                    $"""
                    CREATE TRIGGER {table}_no_truncate
                        BEFORE TRUNCATE ON {table}
                        FOR EACH STATEMENT EXECUTE FUNCTION {function}();
                    """);
            }
        }

        /// <summary>足すだけの表(行の書き換え・削除・表を空にすることを断る)。</summary>
        private static readonly string[] AppendOnlyTables = ["invoice_lines", "invoice_tax_summaries"];

        /// <summary>決めた書き換えだけを通す表と、その守りの関数。</summary>
        private static readonly (string Table, string Function)[] GuardedTables =
        [
            ("invoices", "reject_invoice_change"),
            ("invoice_sales", "reject_invoice_sale_change"),
            ("invoice_number_counters", "reject_invoice_number_change"),
        ];

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 表を消すと、表のトリガーも消える。この期で足した関数は、表のあとに消す(足すだけの表の関数は、ほかの表も使うので残す)
            migrationBuilder.DropTable(
                name: "invoice_lines");

            migrationBuilder.DropTable(
                name: "invoice_number_counters");

            migrationBuilder.DropTable(
                name: "invoice_sales");

            migrationBuilder.DropTable(
                name: "invoice_tax_summaries");

            migrationBuilder.DropTable(
                name: "invoices");

            foreach (var (_, function) in GuardedTables)
            {
                migrationBuilder.Sql($"DROP FUNCTION {function}();");
            }
        }
    }
}
