using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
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

    /// <summary>
    /// 次に、どれかの作業のまとまりが、引当に使う在庫を読み出す直前に、1回だけ <paramref name="interruption"/> を動かす。
    /// 割り込ませた操作は、別の作業のまとまりで、保存まで終える(その中では、もう割り込まない)。
    /// </summary>
    public void BeforeNextAllocatableStockRead(Func<Task> interruption) => _beforeAllocatableStockRead = interruption;

    public IUnitOfWork Begin() => new InterruptingUnitOfWork(inner.Begin(), this);

    private Task InterruptAsync()
    {
        // 先に外してから動かす(割り込ませた操作の中で、もう一度割り込まないように)
        var interruption = Interlocked.Exchange(ref _beforeAllocatableStockRead, null);
        return interruption is null ? Task.CompletedTask : interruption();
    }

    private sealed class InterruptingUnitOfWork(IUnitOfWork inner, InterruptingUnitOfWorkFactory factory)
        : IUnitOfWork, IStockRepository
    {
        public ISalesOrderRepository SalesOrders => inner.SalesOrders;

        public IShipmentRepository Shipments => inner.Shipments;

        public ISaleRepository Sales => inner.Sales;

        public ICompanySettingsRepository CompanySettings => inner.CompanySettings;

        public IStockRepository Stock => this;

        public IStoredDocumentRepository StoredDocuments => inner.StoredDocuments;

        public IAuditLogRepository AuditLogs => inner.AuditLogs;

        public Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default) =>
            inner.SaveChangesAsync(cancellationToken);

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
