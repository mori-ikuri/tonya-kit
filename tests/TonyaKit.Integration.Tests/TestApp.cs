using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Home;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.Persistence;
using TonyaKit.Tests.Shared;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// DBつきのテストの土台。テストごとに別のDBを使い、アプリと同じ登録(Application と Infrastructure)で動かす。
/// 画面とログインのクッキーは含まない(それは筋書きのテストで確かめる)。
/// </summary>
internal sealed class TestApp : IAsyncDisposable
{
    /// <summary>テストの時計の初めの時刻。UTC では 1/4、日本時間では 1/5(日付が変わった後)。</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 1, 4, 16, 30, 0, TimeSpan.Zero);

    /// <summary>受注を確定する人(事務)。監査の記録の「だれが」になる。</summary>
    public static readonly Actor OfficeClerk = new(Guid.CreateVersion7(), "事務(見本)", [UserRole.Office]);

    /// <summary>出荷を確定する人(倉庫)。</summary>
    public static readonly Actor WarehouseWorker = new(Guid.CreateVersion7(), "倉庫(見本)", [UserRole.Warehouse]);

    private readonly TestDatabase _database = new();
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    /// <param name="environmentName">アプリの環境の名前(見本データは、開発の環境のときだけ入る)。</param>
    /// <param name="configureServices">そのテストだけで足す登録(ログインの口など)。渡さなければ、何も足さない。</param>
    public TestApp(string environmentName = "Development", Action<IServiceCollection>? configureServices = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new FakeHostEnvironment(environmentName));
        services.AddSingleton<TimeProvider>(Clock);
        services.AddTonyaKitApplication();
        services.AddTonyaKitInfrastructure(_database.ConnectionString);
        services.AddTonyaKitFileStore(FileStoreRoot);

        // テストのしかけ:作業のまとまりの途中に、ほかの操作を割り込ませられるようにする(何も頼まなければ、そのまま動く)
        services.AddSingleton(provider => new InterruptingUnitOfWorkFactory(
            new EfUnitOfWorkFactory(provider.GetRequiredService<IDbContextFactory<TonyaKitDbContext>>())));
        services.Replace(ServiceDescriptor.Singleton<IUnitOfWorkFactory>(
            provider => provider.GetRequiredService<InterruptingUnitOfWorkFactory>()));

        // テストのしかけ:アプリがDBに打った文を記録できるようにし、コミットの直前に、ほかの操作を割り込ませられるようにする
        // (何も頼まなければ、そのまま動く)。
        // いくつもの集まりを、集まりごとに文を分けずに1つの文で読む読み出しは、知らせではなく例外にして、見落としを見つける
        services.ConfigureDbContext<TonyaKitDbContext>(
            options => options.AddInterceptors(Sql, Commits).ThrowOnMultipleCollectionInclude(), ServiceLifetime.Singleton);

        configureServices?.Invoke(services);

        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        _scope = _provider.CreateAsyncScope();
    }

    public TestClock Clock { get; } = new(StartTime);

    public string ConnectionString => _database.ConnectionString;

    /// <summary>書類のファイルの置き場所。テストごとに別のフォルダにし、終わったら消す。</summary>
    public string FileStoreRoot { get; } = Path.Combine(Path.GetTempPath(), $"tonyakit-files-{Guid.NewGuid():N}");

    public SalesOrderService SalesOrders => Get<SalesOrderService>();

    public ShipmentService Shipments => Get<ShipmentService>();

    /// <summary>売上と納品書(見るだけ)。</summary>
    public SaleService Sales => Get<SaleService>();

    /// <summary>請求書(締め・都度・取り消し・出し直し)。</summary>
    public InvoiceService Invoices => Get<InvoiceService>();

    /// <summary>入金と消込・売掛の読み出し。</summary>
    public CustomerPaymentService Payments => Get<CustomerPaymentService>();

    public PartnerOrderService PartnerOrders => Get<PartnerOrderService>();

    public MasterDataService MasterData => Get<MasterDataService>();

    public StoredDocumentService Documents => Get<StoredDocumentService>();

    /// <summary>注文書の取り込み(取り込む・確定する)。</summary>
    public OrderIntakeService OrderIntakes => Get<OrderIntakeService>();

    /// <summary>監査の記録を探す(読むだけ)。</summary>
    public AuditLogService AuditLogs => Get<AuditLogService>();

    /// <summary>在庫を足す口(開発の道具の add-stock と同じもの)。</summary>
    public StockService Stock => Get<StockService>();

    /// <summary>ホーム(事務のアプリの最初の画面)に出すものを読む(読むだけ)。</summary>
    public HomeService Home => Get<HomeService>();

    public UserManager<AppUser> Users => Get<UserManager<AppUser>>();

    /// <summary>作業のまとまりの途中に、ほかの操作を割り込ませるしかけ。</summary>
    public InterruptingUnitOfWorkFactory Interruptions => Get<InterruptingUnitOfWorkFactory>();

    /// <summary>アプリがDBに打った文を記録するしかけ(文と文のあいだに、ほかの操作を割り込ませることもできる)。</summary>
    public SqlRecorder Sql { get; } = new();

    /// <summary>作業のまとまりが、保存の文を打ち終えて、コミットする直前に、ほかの操作を割り込ませるしかけ。</summary>
    public CommitInterrupter Commits { get; } = new();

    public T Get<T>()
        where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    /// <summary>DBを準備する(マイグレーションと、開発の環境なら見本データ)。</summary>
    public Task<DatabasePreparation> PrepareDatabaseAsync() => Get<IDatabasePreparer>().PrepareAsync();

    public TonyaKitDbContext CreateDbContext() => Get<IDbContextFactory<TonyaKitDbContext>>().CreateDbContext();

    public async Task<Guid> CustomerIdAsync(string code) =>
        (await MasterData.ListCustomersAsync()).Single(customer => customer.Code == code).Id;

    public async Task<ProductOption> ProductAsync(string code) =>
        (await MasterData.ListProductsAsync()).Single(product => product.Code == code);

    public async Task<Guid> UserIdAsync(string userName) =>
        (await Users.FindByNameAsync(userName))?.Id
        ?? throw new InvalidOperationException($"利用者「{userName}」がいません。");

    /// <summary>得意先のはじめの納品先(名前の順)。得意先が無いか、納品先が無ければ null。</summary>
    public async Task<Guid?> ShipToIdAsync(Guid customerId) =>
        (await MasterData.ListShipTosAsync(customerId)).FirstOrDefault()?.Id;

    /// <summary>
    /// 受注の入力を作る。納品先には、その得意先のはじめの納品先を入れる(事務の画面で、納品先が1つの得意先を選んだときと同じ)。
    /// 希望の納期は入れない。
    /// </summary>
    public async Task<SalesOrderDraft> DraftAsync(
        Guid? id, RowVersion? version, Guid customerId, IReadOnlyList<SalesOrderDraftLine> lines) =>
        new(id, version, customerId, await ShipToIdAsync(customerId), null, lines);

    /// <summary>下書きを保存して、その Id を返す。失敗したら、テストを失敗させる。</summary>
    public async Task<Guid> SaveDraftAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var draftLines = new List<SalesOrderDraftLine>();
        foreach (var (productCode, quantity) in lines)
        {
            draftLines.Add(new SalesOrderDraftLine((await ProductAsync(productCode)).Id, quantity));
        }

        var saved = await SalesOrders.SaveDraftAsync(
            await DraftAsync(null, null, await CustomerIdAsync(customerCode), draftLines));
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value.Id;
    }

    /// <summary>
    /// 事務の画面を開いたときと同じように、受注を読み出して、その中身と版を持った入力にする
    /// (数量はバラの数、単価は保存した単価のまま)。
    /// ここで返したものを持ったままにしておくと、「古い画面」になる。
    /// </summary>
    public async Task<SalesOrderDraft> OpenAsync(Guid id)
    {
        var detail = await SalesOrders.FindAsync(id);
        Assert.NotNull(detail);
        return new SalesOrderDraft(
            detail.Id,
            detail.Version,
            detail.CustomerId,
            detail.ShipToId,
            detail.RequestedDeliveryDate,
            detail.Lines
                .Select(line => new SalesOrderDraftLine(line.ProductId, line.Quantity, QuantityUnit.Piece, line.UnitPrice))
                .ToList());
    }

    /// <summary>事務の画面の「確定する」と同じことをする:受注を開き、その中身と版のまま、確定を頼む。</summary>
    public async Task<Result<SalesOrderSaved>> ConfirmAsync(Guid id) =>
        await SalesOrders.ConfirmAsync(await OpenAsync(id), OfficeClerk);

    /// <summary>
    /// 倉庫の画面の「出荷を確定する」と同じことをする:確かめの画面を開き(出荷を読み出し)、その版のまま「確定する」を押す。
    /// ない出荷では、版を付けずに頼む(「見つからない」になる)。
    /// </summary>
    public async Task<Result> ConfirmShipmentAsync(Guid shipmentId)
    {
        var opened = await Shipments.FindAsync(shipmentId);
        return await Shipments.ConfirmAsync(shipmentId, opened?.Version ?? default, WarehouseWorker);
    }

    /// <summary>
    /// 受注を作って確定し、その受注の出荷待ちの出荷を確定する(在庫が足りる商品で使う)。立った売上の Id を返す。
    /// </summary>
    public async Task<Guid> ShipNewAsync(string customerCode, params (string ProductCode, int Quantity)[] lines)
    {
        var orderId = await SaveDraftAsync(customerCode, lines);
        var confirmed = await ConfirmAsync(orderId);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        var orderNumber = (await SalesOrders.FindAsync(orderId))!.Number;
        var pending = (await Shipments.ListPendingAsync()).Single(shipment => shipment.SalesOrderNumber == orderNumber);
        var shipped = await ConfirmShipmentAsync(pending.Id);
        Assert.True(shipped.IsSuccess, shipped.Error?.Message);
        return (await Sales.ListAsync()).Single(sale => sale.ShipmentNumber == pending.Number).Id;
    }

    /// <summary>
    /// 事務の画面の「返品を登録する」と同じことをする:売上を開き、その版のまま、商品ごとに返す数(バラ)を入れて頼む。
    /// </summary>
    public async Task<Result<SaleReturned>> ReturnAsync(Guid saleId, params (string ProductCode, int Quantity)[] lines)
    {
        var sale = await Sales.FindAsync(saleId);
        Assert.NotNull(sale);
        var requestLines = lines
            .Select(line => new SaleReturnRequestLine(
                sale.Lines.Single(saleLine => saleLine.ProductCode == line.ProductCode).Id, line.Quantity))
            .ToList();
        return await Sales.ReturnAsync(new SaleReturnRequest(sale.Id, sale.SalesOrderVersion, requestLines), OfficeClerk);
    }

    /// <summary>
    /// 事務の画面の「赤黒で直す」と同じことをする:売上を開き、その版のまま、商品ごとに直した単価を入れて頼む。
    /// </summary>
    public async Task<Result<SaleReversed>> ReverseAsync(Guid saleId, params (string ProductCode, decimal UnitPrice)[] lines)
    {
        var sale = await Sales.FindAsync(saleId);
        Assert.NotNull(sale);
        var requestLines = lines
            .Select(line => new SaleCorrectionRequestLine(
                sale.Lines.Single(saleLine => saleLine.ProductCode == line.ProductCode).Id, line.UnitPrice))
            .ToList();
        return await Sales.ReverseAsync(new SaleReversalRequest(sale.Id, sale.SalesOrderVersion, requestLines), OfficeClerk);
    }

    /// <summary>
    /// 請求書の画面で「取り消して出し直す」の確かめを開いたときと同じ頼み方を作る:
    /// 請求書を読み出したときの版と、確かめの欄に並ぶ売上(いま出し直したら、出し直した請求書に入る売上)。
    /// </summary>
    public async Task<InvoiceReissueRequest> ReissueRequestAsync(Guid invoiceId, RowVersion version) =>
        new(invoiceId, version, (await Invoices.ListReissueSalesAsync(invoiceId)).Select(sale => sale.SaleId).ToList());

    /// <summary>入力の明細を1行作る(商品は、見本のコードで選ぶ)。</summary>
    public async Task<SalesOrderDraftLine> LineAsync(string productCode, int quantity) =>
        new((await ProductAsync(productCode)).Id, quantity);

    /// <summary>SQLをじかに打つ(DBに直接つないだときの動きや、前の期のDBの形を作るときに使う)。</summary>
    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>SQLをじかに打って、1列目を文字で返す(テーブルの形を確かめるときに使う)。</summary>
    public async Task<List<string>> QueryStringsAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;

        var values = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    /// <summary>
    /// 記録した文を、同じ値でもう一度打って、DBが返す行を数える(1つの文が、どれだけの行を返すかを確かめるときに使う)。
    /// </summary>
    public async Task<long> RowCountOfAsync(RecordedStatement statement)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM ({statement.Sql}) AS counted";
        foreach (var parameter in statement.Parameters.Cast<ICloneable>())
        {
            command.Parameters.Add(parameter.Clone());
        }

        return (long)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// 在庫の引当の合計と、出荷を待っている受注(確定・一部出荷)の明細の引当の合計が合わない商品(あってはならない)。
    /// </summary>
    public Task<List<string>> AllocationMismatchesAsync() => QueryStringsAsync(
        """
        SELECT coalesce(s.product_id, o.product_id)::text
        FROM (SELECT product_id, sum(allocated_quantity) AS allocated FROM stock_levels GROUP BY product_id) s
        FULL JOIN (
            SELECT l.product_id, sum(l.allocated_quantity) AS allocated
            FROM sales_order_lines l JOIN sales_orders so ON so.id = l.sales_order_id
            WHERE so.status IN ('Confirmed', 'PartiallyShipped')
            GROUP BY l.product_id) o ON o.product_id = s.product_id
        WHERE coalesce(s.allocated, 0) <> coalesce(o.allocated, 0)
        """);

    /// <summary>
    /// 在庫・引当・受注・出荷・売上・監査の記録の、いまの行(表の名前・行の版(xmin)・行の中身)。
    /// 操作の前とあとで比べて、何も変わっていないこと(同じ中身での書き直しも無いこと)を確かめるときに使う。
    /// </summary>
    public async Task<List<string>> RecordsAsync()
    {
        string[] tables =
        [
            "stock_levels", "stock_movements", "sales_orders", "sales_order_lines",
            "shipments", "shipment_lines", "sales", "sale_lines", "audit_logs",
        ];
        var rows = new List<string>();
        foreach (var table in tables)
        {
            rows.AddRange(await QueryStringsAsync(
                $"SELECT '{table} ' || t.xmin::text || ' ' || t::text FROM {table} t ORDER BY t::text"));
        }

        return rows;
    }

    /// <summary>在庫の数が、受け払いの合計と合わない在庫(あってはならない)。</summary>
    public Task<List<string>> StockMismatchesAsync() => QueryStringsAsync(
        """
        SELECT l.id::text
        FROM stock_levels l
        LEFT JOIN (SELECT stock_level_id, sum(quantity) AS total FROM stock_movements GROUP BY stock_level_id) m
            ON m.stock_level_id = l.id
        WHERE l.quantity <> coalesce(m.total, 0)
        """);

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
        await _database.DisposeAsync();

        if (Directory.Exists(FileStoreRoot))
        {
            Directory.Delete(FileStoreRoot, recursive: true);
        }
    }
}
