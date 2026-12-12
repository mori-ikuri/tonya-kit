using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Inventory;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// テストのしかけ:作業のまとまりの途中に、ほかの操作を1回だけ割り込ませる。
/// 「読み出している途中に、ほかの人が先に保存した」時を、決まった順で作るために使う。
/// 何も頼まなければ、包んだ作業のまとまりのまま動く。
/// </summary>
internal sealed class InterruptingUnitOfWorkFactory(IUnitOfWorkFactory inner) : IUnitOfWorkFactory
{
    private Func<Task>? _beforeAllocatableStockRead;
    private Func<Task>? _beforeSave;

    /// <summary>
    /// 次に、どれかの作業のまとまりが、引当に使う在庫を読み出す直前に、1回だけ <paramref name="interruption"/> を動かす。
    /// 割り込ませた操作は、別の作業のまとまりで、保存まで終える(その中では、もう割り込まない)。
    /// </summary>
    public void BeforeNextAllocatableStockRead(Func<Task> interruption) => _beforeAllocatableStockRead = interruption;

    /// <summary>
    /// 次に、どれかの作業のまとまりが保存する直前(読み出しを終えたあと)に、1回だけ <paramref name="interruption"/> を動かす。
    /// 割り込ませた操作は、別の作業のまとまりで、保存まで終える(その中では、もう割り込まない)。
    /// </summary>
    public void BeforeNextSave(Func<Task> interruption) => _beforeSave = interruption;

    public IUnitOfWork Begin() => new InterruptingUnitOfWork(inner.Begin(), this);

    // 先に外してから動かす(割り込ませた操作の中で、もう一度割り込まないように)
    private static Task RunOnceAsync(ref Func<Task>? slot)
    {
        var interruption = Interlocked.Exchange(ref slot, null);
        return interruption is null ? Task.CompletedTask : interruption();
    }

    private Task InterruptAsync() => RunOnceAsync(ref _beforeAllocatableStockRead);

    private Task InterruptBeforeSaveAsync() => RunOnceAsync(ref _beforeSave);

    private sealed class InterruptingUnitOfWork(IUnitOfWork inner, InterruptingUnitOfWorkFactory factory)
        : IUnitOfWork, IStockRepository
    {
        public ISalesOrderRepository SalesOrders => inner.SalesOrders;

        public IShipmentRepository Shipments => inner.Shipments;

        public ISaleRepository Sales => inner.Sales;

        public IInvoiceRepository Invoices => inner.Invoices;

        public ICustomerPaymentRepository CustomerPayments => inner.CustomerPayments;

        public ICompanySettingsRepository CompanySettings => inner.CompanySettings;

        public IStockRepository Stock => this;

        public IStoredDocumentRepository StoredDocuments => inner.StoredDocuments;

        public IOrderIntakeRepository OrderIntakes => inner.OrderIntakes;

        public ICustomerProductAliasRepository CustomerProductAliases => inner.CustomerProductAliases;

        public IAuditLogRepository AuditLogs => inner.AuditLogs;

        public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            await factory.InterruptBeforeSaveAsync();
            return await inner.SaveChangesAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => inner.DisposeAsync();

        public Task<Guid?> FindProductIdAsync(string productCode, CancellationToken cancellationToken = default) =>
            inner.Stock.FindProductIdAsync(productCode, cancellationToken);

        public Task<Warehouse?> FindDefaultWarehouseAsync(CancellationToken cancellationToken = default) =>
            inner.Stock.FindDefaultWarehouseAsync(cancellationToken);

        public Task<IReadOnlyList<StockLevel>> ListStockLevelsAsync(
            Guid productId, Guid warehouseId, CancellationToken cancellationToken = default) =>
            inner.Stock.ListStockLevelsAsync(productId, warehouseId, cancellationToken);

        public async Task<IReadOnlyList<StockLevel>> ListAllocatableStockAsync(
            IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
        {
            await factory.InterruptAsync();
            return await inner.Stock.ListAllocatableStockAsync(productIds, cancellationToken);
        }

        public void Add(StockLevel stockLevel) => inner.Stock.Add(stockLevel);
    }
}
