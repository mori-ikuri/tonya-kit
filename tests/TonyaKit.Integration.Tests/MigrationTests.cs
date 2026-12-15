using Microsoft.EntityFrameworkCore;
using TonyaKit.Application.Sales;

namespace TonyaKit.Integration.Tests;

public sealed class MigrationTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "空のDBに、マイグレーションが当たる")]
    public async Task Migrations_apply_to_an_empty_database()
    {
        // このテストのDBは、まだ作られてもいない
        var first = await _app.PrepareDatabaseAsync();

        Assert.Contains(first.AppliedMigrations, migration => migration.EndsWith("_InitialCreate", StringComparison.Ordinal));

        var tables = await _app.QueryStringsAsync(
            "SELECT table_name::text FROM information_schema.tables WHERE table_schema = 'public'");
        string[] expected =
        [
            "company_settings", "customers", "products", "sales_orders", "sales_order_lines", "shipments",
            "users", "roles", "user_roles", "tax_rates", "audit_logs", "stored_documents", "stored_document_versions",
            "ship_tos", "customer_prices", "warehouses", "locations", "stock_levels", "stock_movements",
            "customer_product_aliases", "order_document_intakes", "receivable_versions",
        ];
        Assert.All(expected, table => Assert.Contains(table, tables));
    }

    [Fact(DisplayName = "DBの準備は、何度しても同じ結果になる")]
    public async Task Preparing_twice_applies_nothing_new()
    {
        await _app.PrepareDatabaseAsync();

        var second = await _app.PrepareDatabaseAsync();

        Assert.Empty(second.AppliedMigrations);
    }

    [Fact(DisplayName = "モデルとマイグレーションが、ずれていない")]
    public async Task Model_has_no_pending_changes()
    {
        await using var db = _app.CreateDbContext();

        // ずれていたら、マイグレーションの足し忘れ
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [Fact(DisplayName = "テーブルと列の名前は snake_case")]
    public async Task Tables_and_columns_are_snake_case()
    {
        await _app.PrepareDatabaseAsync();

        // マイグレーションの履歴のテーブルだけは、EF Core の決まった名前のまま
        var names = await _app.QueryStringsAsync(
            """
            SELECT table_name::text || '.' || column_name::text
            FROM information_schema.columns
            WHERE table_schema = 'public' AND table_name <> '__EFMigrationsHistory'
            """);

        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.Matches("^[a-z0-9_]+\\.[a-z0-9_]+$", name));
    }

    [Fact(DisplayName = "伝票の連番は、種類ごとに別のシーケンスから採る")]
    public async Task Document_numbers_come_from_one_sequence_per_kind()
    {
        await _app.PrepareDatabaseAsync();
        var numbers = _app.Get<IDocumentNumberSequence>();

        Assert.Equal(1, await numbers.NextAsync(DocumentKind.SalesOrder));
        Assert.Equal(2, await numbers.NextAsync(DocumentKind.SalesOrder));
        Assert.Equal(1, await numbers.NextAsync(DocumentKind.Shipment));
        Assert.Equal(1, await numbers.NextAsync(DocumentKind.Sale));
        Assert.Equal(1, await numbers.NextAsync(DocumentKind.CustomerPayment));
        Assert.Equal(2, await numbers.NextAsync(DocumentKind.CustomerPayment));
    }
}
