using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Inventory;
using TonyaKit.Application.MasterData;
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

    public TestApp(string environmentName = "Development")
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new FakeHostEnvironment(environmentName));
        services.AddSingleton<TimeProvider>(Clock);
        services.AddTonyaKitApplication();
        services.AddTonyaKitInfrastructure(_database.ConnectionString);
        services.AddTonyaKitFileStore(FileStoreRoot);

        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        _scope = _provider.CreateAsyncScope();
    }

    public TestClock Clock { get; } = new(StartTime);

    public string ConnectionString => _database.ConnectionString;

    /// <summary>書類のファイルの置き場所。テストごとに別のフォルダにし、終わったら消す。</summary>
    public string FileStoreRoot { get; } = Path.Combine(Path.GetTempPath(), $"tonyakit-files-{Guid.NewGuid():N}");

    public SalesOrderService SalesOrders => Get<SalesOrderService>();

    public ShipmentService Shipments => Get<ShipmentService>();

    public PartnerOrderService PartnerOrders => Get<PartnerOrderService>();

    public MasterDataService MasterData => Get<MasterDataService>();

    public StoredDocumentService Documents => Get<StoredDocumentService>();

    /// <summary>在庫を足す口(開発の道具の add-stock と同じもの)。</summary>
    public StockService Stock => Get<StockService>();

    public UserManager<AppUser> Users => Get<UserManager<AppUser>>();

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

    /// <summary>倉庫の画面の「出荷を確定する」と同じことをする。</summary>
    public Task<Result> ConfirmShipmentAsync(Guid shipmentId) => Shipments.ConfirmAsync(shipmentId, WarehouseWorker);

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
