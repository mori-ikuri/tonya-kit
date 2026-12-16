using System.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.Inventory;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;
using TonyaKit.Domain.Tax;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Infrastructure.Persistence;

/// <summary>
/// EF Core を使った、作業のまとまり。1つのユースケースにつき、1つの DbContext を使う。
/// はじめてDBを読むときに、REPEATABLE READ のトランザクションを始め、保存でコミットする。
/// だから、いくつもの表を読んでから決める操作も、どの表も同じ時点の中身で読む(読んでいる途中の、ほかの人の保存は混ざらない)。
/// 読んだあとに、ほかの人が同じ行を変えて先に保存していたら、保存のときにDBが断るので、「ぶつかった」を返す。
/// 文は、どれもトランザクションの中で走らせる(外で走ったら、<see cref="UnitOfWorkTransactionGuard"/> がその場で止める)。
/// </summary>
internal sealed class EfUnitOfWork
    : IUnitOfWork,
        ISalesOrderRepository,
        IShipmentRepository,
        ISaleRepository,
        IInvoiceRepository,
        ICustomerPaymentRepository,
        ICompanySettingsRepository,
        IStockRepository,
        IStoredDocumentRepository,
        IOrderIntakeRepository,
        ICustomerProductAliasRepository,
        IAuditLogRepository
{
    /// <summary>足すだけの表の行。足すことはできるが、書き換えと削除はできない(DBのトリガーも断る)。</summary>
    private static readonly HashSet<Type> AppendOnlyTypes =
    [
        typeof(AuditLog),
        typeof(StoredDocument),
        typeof(StoredDocumentVersion),
        typeof(StockMovement),
        typeof(Sale),
        typeof(SaleLine),
        typeof(InvoiceLine),
        typeof(InvoiceTaxSummary),
        typeof(CustomerPayment),
        typeof(PaymentApplication),
    ];

    /// <summary>
    /// 取り消すときだけ書き換えられる行と、書き換えてよい項目(請求書は状態と取り消した時刻、入れた売上は取り消しの印)。
    /// ほかの項目の書き換えと、行の削除はできない(DBのトリガーも断る)。
    /// </summary>
    private static readonly Dictionary<Type, HashSet<string>> CancelOnlyTypes = new()
    {
        [typeof(Invoice)] = [nameof(Invoice.Status), nameof(Invoice.CancelledAt)],
        [typeof(InvoiceSale)] = [nameof(InvoiceSale.IsCancelled)],
    };

    private readonly TonyaKitDbContext db;

    public EfUnitOfWork(TonyaKitDbContext db)
    {
        this.db = db;
        db.RequiresTransaction = true;
    }

    public ISalesOrderRepository SalesOrders => this;

    public IShipmentRepository Shipments => this;

    public ISaleRepository Sales => this;

    public IInvoiceRepository Invoices => this;

    public ICustomerPaymentRepository CustomerPayments => this;

    public ICompanySettingsRepository CompanySettings => this;

    public IStockRepository Stock => this;

    public IStoredDocumentRepository StoredDocuments => this;

    public IOrderIntakeRepository OrderIntakes => this;

    public ICustomerProductAliasRepository CustomerProductAliases => this;

    public IAuditLogRepository AuditLogs => this;

    // 読み出す口は、どれも、はじめに BeginIfNotStartedAsync を呼ぶ(読み出しを、同じ時点にそろえるため)

    async Task<SalesOrder?> ISalesOrderRepository.FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.SalesOrders.SingleOrDefaultAsync(order => order.Id == id, cancellationToken);
    }

    async Task<IReadOnlyList<SalesOrder>> ISalesOrderRepository.ListWithBackorderAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.SalesOrders
            .Where(order => (order.Status == SalesOrderStatus.Confirmed || order.Status == SalesOrderStatus.PartiallyShipped)
                && order.Lines.Any(line => productIds.Contains(line.ProductId)
                    && line.Quantity - line.AllocatedQuantity - line.ShippedQuantity > 0))
            .OrderBy(order => order.OrderDate)
            .ThenBy(order => order.Id)
            .ToListAsync(cancellationToken);
    }

    void ISalesOrderRepository.Add(SalesOrder order) => db.SalesOrders.Add(order);

    // 版の中身は、受注の行の xmin。保存が通ると、EF Core が、DBの新しい値に入れ替えている
    RowVersion ISalesOrderRepository.VersionOf(SalesOrder order) =>
        new(db.Entry(order).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    // 同じ中身のまま、受注の行を更新する(行の xmin が変わる)。ほかの人が先に受注の行を変えて保存していたら、
    // 保存のときにDBが断る(REPEATABLE READ。SQLSTATE 40001)ので、「ぶつかった」になる
    void ISalesOrderRepository.Touch(SalesOrder order)
    {
        var entry = db.Entry(order);
        if (entry.State == EntityState.Unchanged)
        {
            entry.State = EntityState.Modified;
        }
    }

    async Task<Shipment?> IShipmentRepository.FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Shipments.SingleOrDefaultAsync(shipment => shipment.Id == id, cancellationToken);
    }

    async Task<IReadOnlyList<Shipment>> IShipmentRepository.ListPendingForOrderAsync(
        Guid salesOrderId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        var shipments = await db.Shipments
            .Where(shipment => shipment.SalesOrderId == salesOrderId && shipment.Status == ShipmentStatus.Pending)
            .OrderBy(shipment => shipment.Id)
            .ToListAsync(cancellationToken);

        // この作業のまとまりで、すでに取消にした出荷(まだ保存していない)は、除く
        return shipments.Where(shipment => shipment.Status == ShipmentStatus.Pending).ToList();
    }

    void IShipmentRepository.Add(Shipment shipment) => db.Shipments.Add(shipment);

    // 版の中身は、出荷の行の xmin。明細だけが変わったときも、保存の前に出荷の行を更新して、版を進める
    RowVersion IShipmentRepository.VersionOf(Shipment shipment) =>
        new(db.Entry(shipment).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    async Task<IReadOnlyDictionary<Guid, TaxCategory>> ISaleRepository.GetTaxCategoriesAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Products
            .Where(product => productIds.Contains(product.Id))
            .Select(product => new { product.Id, product.TaxCategory })
            .ToDictionaryAsync(product => product.Id, product => product.TaxCategory, cancellationToken);
    }

    async Task<Sale?> ISaleRepository.FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Sales.SingleOrDefaultAsync(sale => sale.Id == id, cancellationToken);
    }

    async Task<IReadOnlyList<Sale>> ISaleRepository.ListAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Sales
            .Where(sale => ids.Contains(sale.Id))
            .OrderBy(sale => sale.Id)
            .ToListAsync(cancellationToken);
    }

    // 主キーは時刻順のUUID(版7)なので、主キーの順が、立てた順になる
    async Task<IReadOnlyList<Sale>> ISaleRepository.ListByOriginalAsync(
        Guid originalSaleId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Sales
            .Where(sale => sale.OriginalSaleId == originalSaleId)
            .OrderBy(sale => sale.Id)
            .ToListAsync(cancellationToken);
    }

    void ISaleRepository.Add(Sale sale) => db.Sales.Add(sale);

    async Task<InvoiceNumberCounter> IInvoiceRepository.GetNumberCounterAsync(CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.InvoiceNumberCounters
                .SingleOrDefaultAsync(counter => counter.Id == InvoiceNumberCounter.SingletonId, cancellationToken)
            ?? throw new InvalidOperationException("請求書の番号の行がありません。DBの準備(マイグレーション)を確かめてください。");
    }

    // 行・税率ごとの合計・入れた売上も、いっしょに読み出す(請求書の一部)。
    // 1つの文で読むと、3つの数を掛けた数の行が返るので、集まりごとに文を分けて読む(AsSplitQuery)。
    // 分けた文も、作業のまとまりのトランザクションの中で走るので、同じ時点の中身になる
    async Task<Invoice?> IInvoiceRepository.FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Invoices.AsSplitQuery().SingleOrDefaultAsync(invoice => invoice.Id == id, cancellationToken);
    }

    async Task<bool> IInvoiceRepository.HasIssuedClosingInvoiceAsync(
        Guid customerId, DateOnly closingDate, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Invoices.AnyAsync(
            invoice => invoice.CustomerId == customerId
                && invoice.ClosingDate == closingDate
                && invoice.BillingMethod == BillingMethod.Closing
                && invoice.Status == InvoiceStatus.Issued,
            cancellationToken);
    }

    async Task<IReadOnlyList<Sale>> IInvoiceRepository.ListUninvoicedSalesAsync(
        Guid customerId, DateOnly upTo, Guid? ignoringInvoiceId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        var sales = await db.Sales
            .Where(sale => sale.CustomerId == customerId
                && sale.SalesDate <= upTo
                && !db.Invoices.Any(invoice => invoice.Id != ignoringInvoiceId
                    && invoice.Sales.Any(link => link.SaleId == sale.Id && !link.IsCancelled)))
            .ToListAsync(cancellationToken);
        return sales.OrderBy(sale => sale.SalesDate).ThenBy(sale => sale.Number, StringComparer.Ordinal).ToList();
    }

    async Task<bool> IInvoiceRepository.IsInvoicedAsync(Guid saleId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Invoices.AnyAsync(
            invoice => invoice.Sales.Any(link => link.SaleId == saleId && !link.IsCancelled), cancellationToken);
    }

    async Task<Customer?> IInvoiceRepository.FindCustomerAsync(Guid customerId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Customers.SingleOrDefaultAsync(customer => customer.Id == customerId, cancellationToken);
    }

    async Task<IReadOnlyDictionary<Guid, InvoiceProduct>> IInvoiceRepository.GetProductsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Products
            .Where(product => productIds.Contains(product.Id))
            .Select(product => new { product.Id, product.Code, product.Name })
            .ToDictionaryAsync(
                product => product.Id, product => new InvoiceProduct(product.Code, product.Name), cancellationToken);
    }

    async Task<TaxRateTable> IInvoiceRepository.LoadTaxRatesAsync(CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return new TaxRateTable(await db.TaxRates.AsNoTracking().ToListAsync(cancellationToken));
    }

    void IInvoiceRepository.Add(Invoice invoice) => db.Invoices.Add(invoice);

    // 版の中身は、請求書の行の xmin。取り消すと、請求書の行が書き換わるので、版が進む
    RowVersion IInvoiceRepository.VersionOf(Invoice invoice) =>
        new(db.Entry(invoice).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    // 得意先の数(最後の連番・繰り越しの残り)を1つの文で、消込の行の請求書の残りを1つの文で読む。
    // どちらも、作業のまとまりのトランザクションの中で走るので、同じ時点の中身になる(入金の登録の画面の読み出しと同じ形)
    async Task<ReceivableState> ICustomerPaymentRepository.LoadReceivableStateAsync(
        Guid customerId, IReadOnlyCollection<Guid> invoiceIds, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        var totals = await ReceivableQueries
                .TotalsOf(db, db.Customers.Where(customer => customer.Id == customerId))
                .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("入金の得意先が見つかりません。");
        var openAmounts = await ReceivableQueries.IssuedInvoicesOf(db, customerId)
            .Where(invoice => invoiceIds.Contains(invoice.InvoiceId))
            .ToDictionaryAsync(invoice => invoice.InvoiceId, invoice => invoice.OpenAmount, cancellationToken);
        return new ReceivableState(customerId, totals.LastSequence, totals.CarryForwardBalance, openAmounts);
    }

    async Task<bool> ICustomerPaymentRepository.HasApplicationsAsync(Guid invoiceId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.CustomerPayments
            .SelectMany(payment => payment.Applications)
            .AnyAsync(application => application.InvoiceId == invoiceId, cancellationToken);
    }

    // 売掛の版の行を、追跡したまま読んで進める(請求書の番号の行と同じ形。保存で、行を書く)。
    // まだ無ければ、作って足す(保存で INSERT)。FindAsync は、この作業のまとまりで足したばかりの行も返すので、2度呼ばれても行は1つ。
    // 同じ得意先で、ほかの作業のまとまりも進めて先に保存していたら、保存のときにDBが断る
    // (行があれば、同じ行の書き換えどうし。まだ無ければ、主キーの重なり。どちらも SaveChangesAsync が「ぶつかった」にする)。
    // 生の文で先に書かない(保存の前に断られると、SaveChangesAsync の読み替えを通らない)
    async Task ICustomerPaymentRepository.AdvanceReceivableVersionAsync(Guid customerId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        var version = await db.ReceivableVersions.FindAsync([customerId], cancellationToken);
        if (version is null)
        {
            version = ReceivableVersion.StartFor(customerId);
            db.ReceivableVersions.Add(version);
        }

        version.Advance();
    }

    void ICustomerPaymentRepository.Add(CustomerPayment payment) => db.CustomerPayments.Add(payment);

    // 会社の設定は1件だけ持つ(MasterDataQueries と同じ選び方にする)
    async Task<CompanySettings?> ICompanySettingsRepository.FindAsync(CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.CompanySettings.OrderBy(settings => settings.Id).FirstOrDefaultAsync(cancellationToken);
    }

    void ICompanySettingsRepository.Add(CompanySettings settings) => db.CompanySettings.Add(settings);

    RowVersion ICompanySettingsRepository.VersionOf(CompanySettings settings) =>
        new(db.Entry(settings).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    async Task<Guid?> IStockRepository.FindProductIdAsync(string productCode, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Products
            .Where(product => product.Code == productCode)
            .Select(product => (Guid?)product.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    // 棚も、いっしょに読み出す(AutoInclude)
    async Task<Warehouse?> IStockRepository.FindDefaultWarehouseAsync(CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Warehouses.OrderBy(warehouse => warehouse.Code).FirstOrDefaultAsync(cancellationToken);
    }

    async Task<IReadOnlyList<StockLevel>> IStockRepository.ListStockLevelsAsync(
        Guid productId, Guid warehouseId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.StockLevels
            .Where(level => level.ProductId == productId && level.WarehouseId == warehouseId)
            .ToListAsync(cancellationToken);
    }

    async Task<IReadOnlyList<StockLevel>> IStockRepository.ListAllocatableStockAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        var levels = await db.StockLevels
            .Where(level => productIds.Contains(level.ProductId))
            .ToListAsync(cancellationToken);

        // この作業のまとまりで足して、まだ保存していない在庫(初めて在庫を置いた棚)も、引当に使う
        var added = db.ChangeTracker.Entries<StockLevel>()
            .Where(entry => entry.State == EntityState.Added && productIds.Contains(entry.Entity.ProductId))
            .Select(entry => entry.Entity);
        levels = levels.Union(added).ToList();
        if (levels.Count == 0)
        {
            return [];
        }

        // 倉庫のコードの順、棚のコードの順に並べる
        var locationIds = levels.Select(level => level.LocationId).Distinct().ToList();
        var order = await (
            from location in db.Locations.AsNoTracking()
            join warehouse in db.Warehouses.IgnoreAutoIncludes().AsNoTracking() on location.WarehouseId equals warehouse.Id
            where locationIds.Contains(location.Id)
            select new { location.Id, WarehouseCode = warehouse.Code, LocationCode = location.Code })
            .ToDictionaryAsync(location => location.Id, cancellationToken);

        return levels
            .OrderBy(level => order[level.LocationId].WarehouseCode, StringComparer.Ordinal)
            .ThenBy(level => order[level.LocationId].LocationCode, StringComparer.Ordinal)
            .ThenBy(level => level.ProductId)
            .ToList();
    }

    void IStockRepository.Add(StockLevel stockLevel) => db.StockLevels.Add(stockLevel);

    // 版も、いっしょに読み出す(AutoInclude)
    async Task<StoredDocument?> IStoredDocumentRepository.FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.StoredDocuments.SingleOrDefaultAsync(document => document.Id == id, cancellationToken);
    }

    void IStoredDocumentRepository.Add(StoredDocument document) => db.StoredDocuments.Add(document);

    async Task<OrderDocumentIntake?> IOrderIntakeRepository.FindAsync(Guid id, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.OrderDocumentIntakes.SingleOrDefaultAsync(intake => intake.Id == id, cancellationToken);
    }

    void IOrderIntakeRepository.Add(OrderDocumentIntake intake) => db.OrderDocumentIntakes.Add(intake);

    // 版の中身は、取り込みの行の xmin。確定すると、行が書き換わるので、版が進む
    RowVersion IOrderIntakeRepository.VersionOf(OrderDocumentIntake intake) =>
        new(db.Entry(intake).Property<uint>(ConfigurationExtensions.VersionPropertyName).CurrentValue);

    // 得意先の名前で候補を引くとき、名前をそろえて比べるので(Domain の決まり)、全部の得意先を、コードと名前だけ読む
    async Task<IReadOnlyList<IntakeCustomer>> IOrderIntakeRepository.ListCustomersAsync(CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Customers.AsNoTracking()
            .OrderBy(customer => customer.Code)
            .Select(customer => new IntakeCustomer(customer.Id, customer.Code, customer.Name))
            .ToListAsync(cancellationToken);
    }

    async Task<IntakeCustomer?> IOrderIntakeRepository.FindCustomerAsync(Guid customerId, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Customers.AsNoTracking()
            .Where(customer => customer.Id == customerId)
            .Select(customer => new IntakeCustomer(customer.Id, customer.Code, customer.Name))
            .SingleOrDefaultAsync(cancellationToken);
    }

    async Task<IReadOnlyList<IntakeProduct>> IOrderIntakeRepository.ListProductsAsync(
        IReadOnlyCollection<string> codes, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.Products.AsNoTracking()
            .Where(product => codes.Contains(product.Code) || ids.Contains(product.Id))
            .OrderBy(product => product.Code)
            .Select(product => new IntakeProduct(product.Id, product.Code, product.Name))
            .ToListAsync(cancellationToken);
    }

    async Task<IReadOnlyList<CustomerProductAlias>> ICustomerProductAliasRepository.ListAsync(
        Guid customerId, IReadOnlyCollection<string> writtenNames, CancellationToken cancellationToken)
    {
        await BeginIfNotStartedAsync(cancellationToken);
        return await db.CustomerProductAliases
            .Where(alias => alias.CustomerId == customerId && writtenNames.Contains(alias.WrittenName))
            .OrderBy(alias => alias.WrittenName)
            .ToListAsync(cancellationToken);
    }

    void ICustomerProductAliasRepository.Add(CustomerProductAlias alias) => db.CustomerProductAliases.Add(alias);

    void IAuditLogRepository.Add(AuditLog log) => db.AuditLogs.Add(log);

    public async Task<Result> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        TouchOrdersWhoseLinesChanged();
        TouchShipmentsWhoseLinesChanged();
        EnsureAppendOnlyRowsAreOnlyAdded();
        EnsureCancelOnlyRowsAreOnlyCancelled();

        try
        {
            await BeginIfNotStartedAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await db.Database.CommitTransactionAsync(cancellationToken);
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
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, SaleConfiguration.ShipmentIndexName))
        {
            // 同じ出荷の売上を、ほかの人が先に立てていた(出荷1回につき、売上1件。DBの側でも守る)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, SaleConfiguration.ReversalIndexName))
        {
            // 同じ売上を、ほかの人が先に赤黒で直していた(1つの売上は、1回だけ赤黒で直せる。DBの側でも守る)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, InvoiceConfiguration.ActiveSaleIndexName))
        {
            // 同じ売上を、ほかの人が先に、別の請求書に入れていた(同じ売上は、取り消していない2枚の請求書に入らない。DBの側でも守る)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, InvoiceConfiguration.IssuedClosingIndexName))
        {
            // 同じ得意先・同じ締めの日の請求書を、ほかの人が先に出していた(DBの側でも、取り消していないものは1枚だけ)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, InvoiceConfiguration.NumberIndexName))
        {
            // 請求書の番号は、番号の行を進めて採るので、ふつうは重ならない(重なったら、何も保存せずに「ぶつかった」にする)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, CustomerPaymentConfiguration.CustomerSequenceIndexName))
        {
            // 同じ得意先の入金を、ほかの人が先に登録していた(同じ連番になった。得意先ごとの連番は、DBの側でも1つの入金だけ)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, CustomerProductAliasConfiguration.WrittenNameIndexName))
        {
            // 同じ得意先の同じ書き方を、ほかの人が先に呼び名の表に覚えていた(別の注文書の確定。得意先ごとに、同じ書き方は1つだけ)
            return ApplicationErrors.Conflict;
        }
        catch (DbUpdateException exception)
            when (IsUniqueViolationOf(exception, ReceivableVersionConfiguration.PrimaryKeyName))
        {
            // 同じ得意先の売掛の版の行を、ほかの人が先に作っていた(その得意先で、入金の登録か、請求書の取り消し・出し直しが、
            // はじめて、同じ時に走った。行がもうあるときの重なりは、下の「同時に変えられた」になる)
            return ApplicationErrors.Conflict;
        }
        catch (Exception exception) when (IsConcurrencyFailure(exception))
        {
            // 読み出したあとに、ほかの人が同じ行を変えて、先に保存していた。
            // 読み出しを、はじめの読み出しの時点にそろえているので、その行を書き換えようとすると、DBが断る(SQLSTATE 40001)。
            // 2人が、互いの書いている行を待ち合ったときも、DBが片方を断る(デッドロック。SQLSTATE 40P01)
            return ApplicationErrors.Conflict;
        }
    }

    // コミットしていないトランザクション(保存しなかった・保存に失敗した)は、DbContext を閉じるときに取り消される
    public ValueTask DisposeAsync() => db.DisposeAsync();

    /// <summary>
    /// 作業のまとまりのトランザクションを、まだなら、REPEATABLE READ で始める。
    /// REPEATABLE READ では、はじめに文を打った時点の中身が、コミットまで見え続ける(読み出しが、同じ時点にそろう)。
    /// </summary>
    private async Task BeginIfNotStartedAsync(CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        }
    }

    /// <summary>
    /// 保存が、ほかの人の同時の保存のために、DBに断られたか。次の2つを選ぶ。
    /// ・「同時に変えられた」(SQLSTATE 40001。読み出したあとに、ほかの人が同じ行を変えていた)
    /// ・デッドロック(SQLSTATE 40P01。2人が、互いの書いている行を待ち合ったので、DBが片方を断った)
    /// どちらも、少しあとにやり直せば通るかもしれない失敗なので、「ぶつかった」として返す。
    /// Npgsql の既定の実行の仕方は、この失敗を「一時的な失敗」として InvalidOperationException で包むので、中までたどって見る。
    /// DBの断りだけを選ぶ(Domain の守りの例外は、DBの断りを含まないので、ここでは選ばれない)。
    /// </summary>
    internal static bool IsConcurrencyFailure(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException
                {
                    SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected,
                })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>保存が、決めた名前の一意の索引(か主キー)に断られたか。</summary>
    private static bool IsUniqueViolationOf(DbUpdateException exception, string indexName) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } postgres
        && postgres.ConstraintName == indexName;

    /// <summary>
    /// 足すだけの表(監査の記録・保存した書類と版・受け払い・売上と明細・請求書の行と税率ごとの合計・入金と消込の行)の行を、書き換えたり消したりしようとしていたら、
    /// 保存の前に止める。DBのトリガーも断るが、プログラムのまちがいは、ここで早めに見つける。
    /// </summary>
    private void EnsureAppendOnlyRowsAreOnlyAdded()
    {
        var changed = db.ChangeTracker.Entries()
            .Any(entry => AppendOnlyTypes.Contains(entry.Metadata.ClrType)
                && entry.State is EntityState.Modified or EntityState.Deleted);
        if (changed)
        {
            throw new InvalidOperationException(
                "監査の記録・保存した書類・受け払い・売上・請求書の行と税率ごとの合計・入金と消込は、足すだけです。書き換えと削除はできません。");
        }
    }

    /// <summary>
    /// 発行した請求書と、入れた売上の行は、取り消すときだけ書き換える(決めた項目だけ)。消すことはできない。
    /// ほかの書き換えや削除をしようとしていたら、保存の前に止める。DBのトリガーも断るが、プログラムのまちがいは、ここで早めに見つける。
    /// </summary>
    private void EnsureCancelOnlyRowsAreOnlyCancelled()
    {
        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (!CancelOnlyTypes.TryGetValue(entry.Metadata.ClrType, out var cancellable))
            {
                continue;
            }

            var allowed = entry.State switch
            {
                EntityState.Deleted => false,
                EntityState.Modified => entry.Properties
                    .Where(property => property.IsModified)
                    .All(property => cancellable.Contains(property.Metadata.Name)),
                _ => true,
            };
            if (!allowed)
            {
                throw new InvalidOperationException(
                    "発行した請求書は、取り消すほかは、書き換えと削除ができません。直すときは、取り消して出し直します。");
            }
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
            .Select(line => (Guid)line.Property(SalesOrderLineConfiguration.SalesOrderIdPropertyName).CurrentValue!)
            .ToHashSet();

        foreach (var order in db.ChangeTracker.Entries<SalesOrder>())
        {
            if (order.State == EntityState.Unchanged && ordersWithChangedLines.Contains(order.Entity.Id))
            {
                order.State = EntityState.Modified;
            }
        }
    }

    /// <summary>
    /// 明細だけが変わった出荷も、出荷の行を更新する(受注と同じ理由)。
    /// 引き当て直しで出荷待ちの明細が増えたら、版が進むので、前の明細を見て確定しようとした人は「ぶつかった」になる。
    /// </summary>
    private void TouchShipmentsWhoseLinesChanged()
    {
        var shipmentsWithChangedLines = db.ChangeTracker.Entries<ShipmentLine>()
            .Where(line => line.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(line => (Guid)line.Property(ShipmentConfiguration.ShipmentIdPropertyName).CurrentValue!)
            .ToHashSet();

        foreach (var shipment in db.ChangeTracker.Entries<Shipment>())
        {
            if (shipment.State == EntityState.Unchanged && shipmentsWithChangedLines.Contains(shipment.Entity.Id))
            {
                shipment.State = EntityState.Modified;
            }
        }
    }
}

internal sealed class EfUnitOfWorkFactory(IDbContextFactory<TonyaKitDbContext> contextFactory) : IUnitOfWorkFactory
{
    public IUnitOfWork Begin() => new EfUnitOfWork(contextFactory.CreateDbContext());
}
