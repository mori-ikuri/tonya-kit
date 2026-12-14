using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TonyaKit.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrderDocumentIntakes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "customer_product_aliases",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    customer_id = table.Column<Guid>(type: "uuid", nullable: false),
                    written_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    product_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_customer_product_aliases", x => x.id);
                    table.ForeignKey(
                        name: "fk_customer_product_aliases_customers_customer_id",
                        column: x => x.customer_id,
                        principalTable: "customers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_customer_product_aliases_products_product_id",
                        column: x => x.product_id,
                        principalTable: "products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "order_document_intakes",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    file_name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    content_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    sha256 = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    reader_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    reading = table.Column<string>(type: "jsonb", nullable: false),
                    draft = table.Column<string>(type: "jsonb", nullable: false),
                    read_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    read_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    confirmed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    confirmed_by_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    sales_order_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stored_document_id = table.Column<Guid>(type: "uuid", nullable: true),
                    amendments = table.Column<string>(type: "jsonb", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_order_document_intakes", x => x.id);
                    table.CheckConstraint("ck_order_document_intakes_status", "(status = 'Read' AND confirmed_by_user_id IS NULL AND confirmed_by_name IS NULL AND confirmed_at IS NULL AND sales_order_id IS NULL AND stored_document_id IS NULL AND amendments IS NULL) OR (status = 'Confirmed' AND confirmed_by_user_id IS NOT NULL AND confirmed_by_name IS NOT NULL AND confirmed_at IS NOT NULL AND sales_order_id IS NOT NULL AND stored_document_id IS NOT NULL AND amendments IS NOT NULL)");
                    table.ForeignKey(
                        name: "fk_order_document_intakes_sales_orders_sales_order_id",
                        column: x => x.sales_order_id,
                        principalTable: "sales_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_order_document_intakes_stored_documents_stored_document_id",
                        column: x => x.stored_document_id,
                        principalTable: "stored_documents",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_customer_product_aliases_customer_id_written_name",
                table: "customer_product_aliases",
                columns: new[] { "customer_id", "written_name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_customer_product_aliases_product_id",
                table: "customer_product_aliases",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_document_intakes_read_at",
                table: "order_document_intakes",
                column: "read_at");

            migrationBuilder.CreateIndex(
                name: "ix_order_document_intakes_sales_order_id",
                table: "order_document_intakes",
                column: "sales_order_id");

            migrationBuilder.CreateIndex(
                name: "ix_order_document_intakes_stored_document_id",
                table: "order_document_intakes",
                column: "stored_document_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "customer_product_aliases");

            migrationBuilder.DropTable(
                name: "order_document_intakes");
        }
    }
}
