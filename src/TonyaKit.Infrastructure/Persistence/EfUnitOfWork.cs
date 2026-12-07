using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>EF Core を使った、作業のまとまり。1つのユースケースにつき、1つの DbContext を使う。</summary>
internal sealed class EfUnitOfWork(TonyaKitDbContext db)
    : IUnitOfWork, ISalesOrderRepository, IShipmentRepository, ICompanySettingsRepository
{
    public ISalesOrderRepository SalesOrders => this;

    public IShipmentRepository Shipments => this;

    public ICompanySettingsRepository CompanySettings => this;

    Task<SalesOrder?> ISalesOrderRepository.FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.SalesOrders.SingleOrDefaultAsync(order => order.Id == id, cancellationToken);

    void ISalesOrderRepository.Add(SalesOrder order) => db.SalesOrders.Add(order);

    // 版の中身は、受注の行の xmin。保存が通ると、EF Core が、DBの新しい値に入れ替えている
    RowVersion ISalesOrderRepository.VersionOf(SalesOrder order) =>
        new(db.Entry(order).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    Task<Shipment?> IShipmentRepository.FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.Shipments.SingleOrDefaultAsync(shipment => shipment.Id == id, cancellationToken);

    void IShipmentRepository.Add(Shipment shipment) => db.Shipments.Add(shipment);

    // 会社の設定は1件だけ持つ(MasterDataQueries と同じ選び方にする)
    Task<CompanySettings?> ICompanySettingsRepository.FindAsync(CancellationToken cancellationToken) =>
        db.CompanySettings.OrderBy(settings => settings.Id).FirstOrDefaultAsync(cancellationToken);

    void ICompanySettingsRepository.Add(CompanySettings settings) => db.CompanySettings.Add(settings);

    RowVersion ICompanySettingsRepository.VersionOf(CompanySettings settings) =>
        new(db.Entry(settings).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        TouchOrdersWhoseLinesChanged();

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
    }

    public ValueTask DisposeAsync() => db.DisposeAsync();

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
