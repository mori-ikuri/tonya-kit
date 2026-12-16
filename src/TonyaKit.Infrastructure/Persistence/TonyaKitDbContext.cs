using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;
using TonyaKit.Domain.Tax;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// DBの入口。Infrastructure の外には見せない(画面はDBを直接さわらず、Application のユースケースを通す)。
/// </summary>
internal sealed class TonyaKitDbContext(DbContextOptions<TonyaKitDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options)
{
    /// <summary>
    /// 文を、どれもトランザクションの中で走らせる DbContext か(外で走ったら、<see cref="UnitOfWorkTransactionGuard"/> がその場で止める)。
    /// 作業のまとまりと、いくつもの文に分けて、同じ時点の中身で読む読み出し(請求書の詳細・出し直しで入る売上・
    /// 入金の登録の画面・入金の詳しく・請求書の消込)が、この印を立てる。
    /// </summary>
    public bool RequiresTransaction { get; set; }

    public DbSet<CompanySettings> CompanySettings => Set<CompanySettings>();

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<ShipTo> ShipTos => Set<ShipTo>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<CustomerPrice> CustomerPrices => Set<CustomerPrice>();

    /// <summary>呼び名の表(得意先の書き方 → 自社の商品)。</summary>
    public DbSet<CustomerProductAlias> CustomerProductAliases => Set<CustomerProductAlias>();

    public DbSet<Warehouse> Warehouses => Set<Warehouse>();

    public DbSet<Location> Locations => Set<Location>();

    public DbSet<StockLevel> StockLevels => Set<StockLevel>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<SalesOrder> SalesOrders => Set<SalesOrder>();

    /// <summary>受注の明細(ふだんは、受注といっしょに読み書きする。出荷の明細の読み出しで使う)。</summary>
    public DbSet<SalesOrderLine> SalesOrderLines => Set<SalesOrderLine>();

    public DbSet<Shipment> Shipments => Set<Shipment>();

    public DbSet<Sale> Sales => Set<Sale>();

    public DbSet<TaxRate> TaxRates => Set<TaxRate>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <summary>請求書の番号の行(1行だけ)。</summary>
    public DbSet<InvoiceNumberCounter> InvoiceNumberCounters => Set<InvoiceNumberCounter>();

    /// <summary>入金(消込の行といっしょに読み書きする)。</summary>
    public DbSet<CustomerPayment> CustomerPayments => Set<CustomerPayment>();

    /// <summary>売掛の版の行(得意先ごとに1行。入金の登録と、請求書の取り消し・出し直しが進める)。</summary>
    public DbSet<ReceivableVersion> ReceivableVersions => Set<ReceivableVersion>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<StoredDocument> StoredDocuments => Set<StoredDocument>();

    public DbSet<StoredDocumentVersion> StoredDocumentVersions => Set<StoredDocumentVersion>();

    /// <summary>注文書の取り込み(読み取りの結果・下書き・直した所は、jsonb の列)。</summary>
    public DbSet<OrderDocumentIntake> OrderDocumentIntakes => Set<OrderDocumentIntake>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // 伝票の連番。種類ごとに1つのシーケンスで採番する
        builder.HasSequence<long>(Sequences.SalesOrderNumber);
        builder.HasSequence<long>(Sequences.ShipmentNumber);
        builder.HasSequence<long>(Sequences.SaleNumber);
        builder.HasSequence<long>(Sequences.CustomerPaymentNumber);

        builder.ConfigureIdentityTables();
        builder.ApplyConfigurationsFromAssembly(typeof(TonyaKitDbContext).Assembly);
    }
}
