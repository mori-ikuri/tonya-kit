using Microsoft.EntityFrameworkCore;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 作業のまとまりの守り(1-2のレビューからの直し)。
/// ・読み出しが、作業のまとまりのトランザクションの外で走ったら、その場で止まる。
/// ・保存がデッドロック(SQLSTATE 40P01)で断られたときも、「ぶつかった」として返す。
/// </summary>
public sealed class UnitOfWorkGuardTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "作業のまとまりの DbContext で、トランザクションを始めずに読むと、その場で止まる")]
    public async Task Reading_outside_the_transaction_of_a_unit_of_work_fails_at_once()
    {
        await using var db = _app.CreateDbContext();
        await using var unitOfWork = new EfUnitOfWork(db);

        // 読み出しの口を通さずに読む(新しい口で、トランザクションを始め忘れたときと同じ)
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => db.Products.CountAsync());

        Assert.Contains("トランザクションの外", exception.Message);
    }

    [Fact(DisplayName = "作業のまとまりの DbContext でも、トランザクションの中なら読める")]
    public async Task Reading_inside_the_transaction_of_a_unit_of_work_works()
    {
        await using var db = _app.CreateDbContext();
        await using var unitOfWork = new EfUnitOfWork(db);
        await db.Database.BeginTransactionAsync();

        Assert.Equal(30, await db.Products.CountAsync());
    }

    [Fact(DisplayName = "印を立てていない DbContext(一覧などの読み出し)は、見張りの対象にならない")]
    public async Task Other_contexts_are_not_watched()
    {
        await using var db = _app.CreateDbContext();

        Assert.False(db.RequiresTransaction);
        Assert.Equal(30, await db.Products.CountAsync());
    }

    [Fact(DisplayName = "作業のまとまりの読み出しの口は、どれも、はじめに呼んでもトランザクションの中で読む")]
    public async Task Every_read_of_the_unit_of_work_starts_the_transaction()
    {
        // 口ごとに、新しい作業のまとまりで、はじめに呼ぶ(始め忘れた口があれば、見張りが止める)
        var productId = (await _app.ProductAsync("P0001")).Id;

        // 入金の売掛のいまは、得意先が無いとプログラムのまちがい(例外)にするので、在る得意先で読む
        var customerId = await _app.CustomerIdAsync("C0001");
        Func<IUnitOfWork, Task>[] reads =
        [
            unitOfWork => unitOfWork.SalesOrders.FindAsync(Guid.Empty),
            unitOfWork => unitOfWork.SalesOrders.ListWithBackorderAsync([productId]),
            unitOfWork => unitOfWork.Shipments.FindAsync(Guid.Empty),
            unitOfWork => unitOfWork.Shipments.ListPendingForOrderAsync(Guid.Empty),
            unitOfWork => unitOfWork.Sales.FindAsync(Guid.Empty),
            unitOfWork => unitOfWork.Sales.ListAsync([Guid.Empty]),
            unitOfWork => unitOfWork.Sales.ListByOriginalAsync(Guid.Empty),
            unitOfWork => unitOfWork.Sales.GetTaxCategoriesAsync([productId]),
            unitOfWork => unitOfWork.Invoices.GetNumberCounterAsync(),
            unitOfWork => unitOfWork.Invoices.FindAsync(Guid.Empty),
            unitOfWork => unitOfWork.Invoices.HasIssuedClosingInvoiceAsync(Guid.Empty, new DateOnly(2026, 1, 20)),
            unitOfWork => unitOfWork.Invoices.ListUninvoicedSalesAsync(Guid.Empty, new DateOnly(2026, 1, 20), null),
            unitOfWork => unitOfWork.Invoices.IsInvoicedAsync(Guid.Empty),
            unitOfWork => unitOfWork.Invoices.FindCustomerAsync(Guid.Empty),
            unitOfWork => unitOfWork.Invoices.GetProductsAsync([productId]),
            unitOfWork => unitOfWork.Invoices.LoadTaxRatesAsync(),
            unitOfWork => unitOfWork.CompanySettings.FindAsync(),
            unitOfWork => unitOfWork.Stock.FindProductIdAsync("P0001"),
            unitOfWork => unitOfWork.Stock.FindDefaultWarehouseAsync(),
            unitOfWork => unitOfWork.Stock.ListStockLevelsAsync(productId, Guid.Empty),
            unitOfWork => unitOfWork.Stock.ListAllocatableStockAsync([productId]),
            unitOfWork => unitOfWork.StoredDocuments.FindAsync(Guid.Empty),
            unitOfWork => unitOfWork.OrderIntakes.FindAsync(Guid.Empty),
            unitOfWork => unitOfWork.OrderIntakes.ListCustomersAsync(),
            unitOfWork => unitOfWork.OrderIntakes.FindCustomerAsync(Guid.Empty),
            unitOfWork => unitOfWork.OrderIntakes.ListProductsAsync(["P0001"], [productId]),
            unitOfWork => unitOfWork.CustomerProductAliases.ListAsync(Guid.Empty, ["お茶 500ペット"]),
            unitOfWork => unitOfWork.CustomerPayments.LoadReceivableStateAsync(customerId, [Guid.Empty]),
            unitOfWork => unitOfWork.CustomerPayments.HasApplicationsAsync(Guid.Empty),
            unitOfWork => unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(customerId),
        ];

        foreach (var read in reads)
        {
            await using var unitOfWork = new EfUnitOfWorkFactory(_app.Get<IDbContextFactory<TonyaKitDbContext>>()).Begin();
            await read(unitOfWork);
        }
    }

    [Theory(DisplayName = "DBの断りのうち、同時に変えられた(40001)とデッドロック(40P01)を、「ぶつかった」に分ける")]
    [InlineData(PostgresErrorCodes.SerializationFailure, true)]
    [InlineData(PostgresErrorCodes.DeadlockDetected, true)]
    [InlineData(PostgresErrorCodes.UniqueViolation, false)]
    [InlineData(PostgresErrorCodes.LockNotAvailable, false)]
    [InlineData(PostgresErrorCodes.RaiseException, false)]
    public void Concurrency_failures_are_told_apart(string sqlState, bool expected)
    {
        var postgres = new PostgresException("見本の断り", "ERROR", "ERROR", sqlState);

        // Npgsql の実行の仕方は「一時的な失敗」を InvalidOperationException で包み、EF Core の保存は DbUpdateException で包む
        Assert.Equal(expected, EfUnitOfWork.IsConcurrencyFailure(postgres));
        Assert.Equal(expected, EfUnitOfWork.IsConcurrencyFailure(new DbUpdateException("保存", postgres)));
        Assert.Equal(expected, EfUnitOfWork.IsConcurrencyFailure(
            new InvalidOperationException("一時的な失敗", new DbUpdateException("保存", postgres))));
    }

    [Fact(DisplayName = "DBの断りを含まない例外(Domain の守りなど)は、「ぶつかった」にしない")]
    public void Other_exceptions_are_not_concurrency_failures()
    {
        Assert.False(EfUnitOfWork.IsConcurrencyFailure(new InvalidOperationException("守り")));
        Assert.False(EfUnitOfWork.IsConcurrencyFailure(
            new InvalidOperationException("包んだ守り", new ArgumentException("中の守り"))));
    }
}
