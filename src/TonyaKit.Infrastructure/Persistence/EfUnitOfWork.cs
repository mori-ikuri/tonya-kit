using Microsoft.EntityFrameworkCore;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>EF Core を使った、作業のまとまり。1つのユースケースにつき、1つの DbContext を使う。</summary>
internal sealed class EfUnitOfWork(TonyaKitDbContext db)
    : IUnitOfWork,
        ISalesOrderRepository,
        IShipmentRepository,
        ICompanySettingsRepository,
        IStockRepository,
        IStoredDocumentRepository,
        IAuditLogRepository
{
    /// <summary>足すだけの表の行。足すことはできるが、書き換えと削除はできない(DBのトリガーも断る)。</summary>
    private static readonly HashSet<Type> AppendOnlyTypes =
        [typeof(AuditLog), typeof(StoredDocument), typeof(StoredDocumentVersion), typeof(StockMovement)];

    public ISalesOrderRepository SalesOrders => this;

    public IShipmentRepository Shipments => this;

    public ICompanySettingsRepository CompanySettings => this;

    public IStockRepository Stock => this;

    public IStoredDocumentRepository StoredDocuments => this;

    public IAuditLogRepository AuditLogs => this;

    Task<SalesOrder?> ISalesOrderRepository.FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.SalesOrders.SingleOrDefaultAsync(order => order.Id == id, cancellationToken);

    void ISalesOrderRepository.Add(SalesOrder order) => db.SalesOrders.Add(order);

    // 版の中身は、受注の行の xmin。保存が通ると、EF Core が、DBの新しい値に入れ替えている
    RowVersion ISalesOrderRepository.VersionOf(SalesOrder order) =>
        new(db.Entry(order).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    Task<Shipment?> IShipmentRepository.FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Shipments.SingleOrDefaultAsync(shipment => shipment.Id == id, cancellationToken);

    async Task<IReadOnlyList<Shipment>> IShipmentRepository.ListPendingForOrderAsync(
        Guid salesOrderId, CancellationToken cancellationToken) =>
        await db.Shipments
            .Where(shipment => shipment.SalesOrderId == salesOrderId && shipment.Status == ShipmentStatus.Pending)
            .OrderBy(shipment => shipment.Id)
            .ToListAsync(cancellationToken);

    void IShipmentRepository.Add(Shipment shipment) => db.Shipments.Add(shipment);

    // 会社の設定は1件だけ持つ(MasterDataQueries と同じ選び方にする)
    Task<CompanySettings?> ICompanySettingsRepository.FindAsync(CancellationToken cancellationToken) =>
        db.CompanySettings.OrderBy(settings => settings.Id).FirstOrDefaultAsync(cancellationToken);

    void ICompanySettingsRepository.Add(CompanySettings settings) => db.CompanySettings.Add(settings);

    RowVersion ICompanySettingsRepository.VersionOf(CompanySettings settings) =>
        new(db.Entry(settings).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    async Task<Guid?> IStockRepository.FindProductIdAsync(string productCode, CancellationToken cancellationToken) =>
        await db.Products
            .Where(product => product.Code == productCode)
            .Select(product => (Guid?)product.Id)
            .SingleOrDefaultAsync(cancellationToken);

    // 棚も、いっしょに読み出す(AutoInclude)
    Task<Warehouse?> IStockRepository.FindDefaultWarehouseAsync(CancellationToken cancellationToken) =>
        db.Warehouses.OrderBy(warehouse => warehouse.Code).FirstOrDefaultAsync(cancellationToken);

    async Task<IReadOnlyList<StockLevel>> IStockRepository.ListStockLevelsAsync(
        Guid productId, Guid warehouseId, CancellationToken cancellationToken) =>
        await db.StockLevels
            .Where(level => level.ProductId == productId && level.WarehouseId == warehouseId)
            .ToListAsync(cancellationToken);

    void IStockRepository.Add(StockLevel stockLevel) => db.StockLevels.Add(stockLevel);

    // 版も、いっしょに読み出す(AutoInclude)
    Task<StoredDocument?> IStoredDocumentRepository.FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.StoredDocuments.SingleOrDefaultAsync(document => document.Id == id, cancellationToken);

    void IStoredDocumentRepository.Add(StoredDocument document) => db.StoredDocuments.Add(document);

    void IAuditLogRepository.Add(AuditLog log) => db.AuditLogs.Add(log);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        TouchOrdersWhoseLinesChanged();
        EnsureAppendOnlyRowsAreOnlyAdded();

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            // 読み出してから保存するまでに、ほかの人が同じ行を更新していた
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, StoredDocumentVersionConfiguration.VersionIndexName))
        {
            // 同じ書類の同じ版の次を、ほかの人が先に足していた
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, CompanySettingsConfiguration.SingleRowIndexName))
        {
            // まだ会社の設定が無いときに、ほかの人が先に作っていた(会社の設定は、DBの側でも1行だけ)
            return ApplicationErrors.Conflict;
        }
    }

    public ValueTask DisposeAsync() => db.DisposeAsync();

    /// <summary>保存が、決めた名前の一意の索引に断られたか。</summary>
    private static bool IsUniqueViolationOf(DbUpdateException exception, string indexName) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && postgres.ConstraintName == indexName;

    /// <summary>
    /// 足すだけの表(監査の記録・保存した書類と版・受け払い)の行を、書き換えたり消したりしようとしていたら、保存の前に止める。
    /// DBのトリガーも断るが、プログラムのまちがいは、ここで早めに見つける。
    /// </summary>
    private void EnsureAppendOnlyRowsAreOnlyAdded()
    {
        var changed = db.ChangeTracker.Entries()
            .Any(entry => AppendOnlyTypes.Contains(entry.Metadata.ClrType)
                && entry.State is EntityState.Modified or EntityState.Deleted);
        if (changed)
        {
            throw new InvalidOperationException(
                "監査の記録・保存した書類・受け払いは、足すだけです。書き換えと削除はできません。");
        }
    }

    /// <summary>
    /// 明細だけが変わった受注も、受注の行を更新する。
    /// こうしないと、受注の行の xmin が変わらず、「明細を直している間に、ほかの人が確定した」
    /// というぶつかりを見つけられない(確定した伝票が書き換わってしまう)。
    /// </summary>
    private void TouchOrdersWhoseLinesChanged()
    {
        db.ChangeTracker.DetectChanges();

        var ordersWithChangedLines = db.ChangeTracker.Entries<SalesOrderLine>()
            .Where(line => line.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(line => (Guid)line.Property("SalesOrderId").CurrentValue!)
            .ToHashSet();

        foreach (var order in db.ChangeTracker.Entries<SalesOrder>())
        {
            if (order.State == EntityState.Unchanged && ordersWithChangedLines.Contains(order.Entity.Id))
            {
                order.State = EntityState.Modified;
            }
        }
    }
}

internal sealed class EfUnitOfWorkFactory(IDbContextFactory<TonyaKitDbContext> contextFactory) : IUnitOfWorkFactory
{
    public IUnitOfWork Begin() => new EfUnitOfWork(contextFactory.CreateDbContext());
}
