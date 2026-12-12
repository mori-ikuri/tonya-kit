using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Playwright;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Documents;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Auth;
using TonyaKit.Infrastructure;
using TonyaKit.Infrastructure.Clock;
using TonyaKit.Infrastructure.Files;
using TonyaKit.Infrastructure.Persistence;
using TonyaKit.Tests.Shared;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 筋書きのテストの舞台。テスト用のDBを準備し、3つのアプリを本物と同じく別々のプロセスで起こし、ブラウザを開く。
/// 起こすのに時間がかかるので、筋書きのテスト全体で1回だけ行う。
/// </summary>
public sealed class ScenarioFixture : IAsyncLifetime
{
    private readonly TestDatabase _database = new();
    private readonly List<AppProcess> _apps = [];

    // 時計のファイルなど、このテストのあいだだけ使うものの置き場所。終わったら消す
    private readonly string _workDirectory =
        Path.Combine(Path.GetTempPath(), $"tonyakit-scenario-{Guid.NewGuid():N}");

    // 終わったときに残すアプリの記録のファイル名の頭(もう1つの舞台の記録を、この舞台の記録で上書きしないように)
    private readonly string _logPrefix;

    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public ScenarioFixture()
        : this(logPrefix: "")
    {
    }

    /// <summary>
    /// もう1つの舞台(<see cref="AcceptanceStage"/>)を作るときに使う。アプリの記録を、頭に <paramref name="logPrefix"/> を付けた名前で残す。
    /// DB・時計・書類の置き場所・アプリのポートは、舞台ごとに新しく決まる(<see cref="TestDatabase"/> の名前と、作業の場所は、毎回新しい名前。
    /// ポートは、空いているものをアプリが選ぶ)ので、2つの舞台はぶつからない。ぶつかるのは、記録のファイル名だけ。
    /// </summary>
    internal ScenarioFixture(string logPrefix)
    {
        _logPrefix = logPrefix;
        Directory.CreateDirectory(_workDirectory);
        Clock = new ScenarioClock(Path.Combine(_workDirectory, "clock.txt"));
    }

    /// <summary>うまくいかなかったときに見るもの(画面の写しと、アプリの記録)の置き場所。</summary>
    public static string ArtifactsDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "scenario-artifacts");

    /// <summary>
    /// 3つのアプリと開発の道具が使う時計。ふだんは本物の時計で、日付を決めた筋書きの間だけ、決めた日付になる。
    /// 筋書きが終わるたびに、本物の時計に戻す(<see cref="RunAsync(string, Func{IPage, Task})"/>)。
    /// </summary>
    public ScenarioClock Clock { get; }

    public string OfficeUrl { get; private set; } = "";

    public string WarehouseUrl { get; private set; } = "";

    public string PortalUrl { get; private set; } = "";

    /// <summary>書類のファイルの置き場所(3つのアプリと開発の道具と、<see cref="StoreDocumentAsync"/> が使う。このテストの間だけ)。</summary>
    private string FileStoreRoot => Path.Combine(_workDirectory, "files");

    public async Task InitializeAsync()
    {
        try
        {
            // DBの準備は、手順書と同じ命令(prepare-db)で行う
            await RunDevToolAsync(["prepare-db"]);

            var office = StartAppAsync("office", "TonyaKit.Office");
            var warehouse = StartAppAsync("warehouse", "TonyaKit.Warehouse");
            var portal = StartAppAsync("portal", "TonyaKit.Portal");
            OfficeUrl = (await office).BaseUrl;
            WarehouseUrl = (await warehouse).BaseUrl;
            PortalUrl = (await portal).BaseUrl;

            _playwright = await Playwright.CreateAsync();

            // 環境変数 CHROME_PATH があれば、その Chrome を使う。なければ、Playwright の Chromium を使う
            var chromePath = Environment.GetEnvironmentVariable("CHROME_PATH");
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                ExecutablePath = string.IsNullOrWhiteSpace(chromePath) ? null : chromePath,
            });
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();

        Directory.CreateDirectory(ArtifactsDirectory);
        foreach (var app in _apps)
        {
            await app.DisposeAsync();
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDirectory, $"{_logPrefix}{app.Name}.log"), app.Log);
        }

        _apps.Clear();
        await _database.DisposeAsync();

        if (Directory.Exists(_workDirectory))
        {
            Directory.Delete(_workDirectory, recursive: true);
        }
    }

    /// <summary>
    /// 新しいブラウザ(クッキーが空)で、筋書きを1本通す。
    /// 失敗したら、そのときの画面を写して残す。
    /// </summary>
    public async Task RunAsync(string name, Func<IPage, Task> scenario)
    {
        await using var context = await NewContextAsync();

        var page = await context.NewPageAsync();
        try
        {
            await scenario(page);
        }
        catch
        {
            await SaveScreenshotAsync(page, name);
            throw;
        }
        finally
        {
            // 日付を決めた筋書きのあとも、次の筋書きは本物の時計で始める
            Clock.Reset();
        }
    }

    /// <summary>
    /// 2人が同じときに使う筋書きを、1本通す。クッキーを分けた2つのブラウザ(別々の人)を開く。
    /// 失敗したら、そのときの2つの画面を写して残す。
    /// </summary>
    public async Task RunAsync(string name, Func<IPage, IPage, Task> scenario)
    {
        await using var firstContext = await NewContextAsync();
        await using var secondContext = await NewContextAsync();

        var first = await firstContext.NewPageAsync();
        var second = await secondContext.NewPageAsync();
        try
        {
            await scenario(first, second);
        }
        catch
        {
            await SaveScreenshotAsync(first, $"{name}-1");
            await SaveScreenshotAsync(second, $"{name}-2");
            throw;
        }
        finally
        {
            Clock.Reset();
        }
    }

    /// <summary>
    /// テストのDBに、SQLをじかに打つ。筋書きのあとの片付け(変えた見本データを戻す)だけに使う。
    /// 筋書きの中身は、画面から操作する。
    /// </summary>
    public async Task ExecuteSqlAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// 利用者の印(ASP.NET Core Identity の SecurityStamp)を、新しい値にする。筋書きの準備だけに使う。
    /// 印が変わると、その利用者の前のログインは、ログインの確かめ(ログインから一定の時間より後に開いたとき)で切られる。
    /// DBを作り直したとき(前のログインの利用者が、もういない)や、パスワードを変えたときと同じ確かめの道を通るので、
    /// その道を、画面から確かめるために使う(期1には、パスワードを変える画面が無く、利用者の型はアプリの外に見せないので、SQLで変える)。
    /// </summary>
    public async Task RenewSecurityStampAsync(string userName)
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE users SET security_stamp = @stamp WHERE user_name = @name";
        command.Parameters.AddWithValue("stamp", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("name", userName);
        if (await command.ExecuteNonQueryAsync() != 1)
        {
            throw new InvalidOperationException($"利用者 {userName} がいません。");
        }
    }

    /// <summary>
    /// テストのDBの表に、別のつなぎで鍵をかけて、アプリがその表を読みにいったら、鍵を放すまで待たせる。
    /// 画面の読み込み(DBを読む)の途中に、押し下げがサーバーに届く筋書きを、時間に頼らずに作るためだけに使う
    /// (読み込みは短いので、鍵が無いと、押し下げより先に終わることがある)。
    /// <c>await using</c> で使い、鍵は、その終わりに必ず放す。鍵をかけている間は、その表を読むほかの操作も止まるので、
    /// 鍵の間には、確かめたい押し下げのほかの操作をしない。
    /// </summary>
    public Task<TableLock> LockTableAsync(string table) => TableLock.AcquireAsync(_database.ConnectionString, table);

    /// <summary>
    /// 商品の在庫の数(棚の合計。バラ)を、テストのDBから読む。筋書きの確かめだけに使う
    /// (在庫を見る画面は期2で入るので、それまでは、出荷で在庫が減ったことを、DBで確かめる)。
    /// </summary>
    public async Task<int> StockOfAsync(string productCode)
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT coalesce(sum(s.quantity), 0)::int FROM stock_levels s JOIN products p ON p.id = s.product_id WHERE p.code = @code";
        command.Parameters.AddWithValue("code", productCode);
        return (int)(await command.ExecuteScalarAsync() ?? 0);
    }

    /// <summary>
    /// その番号の伝票(売上・請求書など)を対象にした監査の記録を、古い順に、テストのDBから読む。筋書きの確かめだけに使う
    /// (記録に残ったことを、画面を通さずに、DBで確かめる。監査の記録の画面で探せることは、その画面の筋書き(AuditLogScreenTests)で確かめる)。
    /// </summary>
    public async Task<IReadOnlyList<AuditRecord>> AuditRecordsOfAsync(string targetNumber)
    {
        await using var connection = new NpgsqlConnection(_database.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT action, actor_name, after::text FROM audit_logs WHERE target_number = @number ORDER BY occurred_at, id";
        command.Parameters.AddWithValue("number", targetNumber);

        var records = new List<AuditRecord>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            records.Add(new AuditRecord(
                reader.GetString(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2)));
        }

        return records;
    }

    /// <summary>
    /// 書類を、書類の保存のユースケース(<see cref="StoredDocumentService.StoreAsync"/>)で、テストのDBと書類の置き場所
    /// (3つのアプリと同じもの)に保存し、書類の Id を返す。保存した人は、事務(見本)。筋書きの準備だけに使う
    /// (画面から書類が入る入口は、注文書の取り込み(確定すると、原本が保存した書類になる。PDF と画像だけ)で、仕入先の請求書は期2。
    /// 差し替えの画面と、ファイルを開く口の、中身の種類ごとの返し方(HTML・文字・SVG も)を確かめるために、受け取った書類を、ここから置く)。
    /// </summary>
    public async Task<Guid> StoreDocumentAsync(StoredDocumentUpload upload)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTonyaKitApplication();
        services.AddTonyaKitInfrastructure(_database.ConnectionString);
        services.AddTonyaKitFileStore(FileStoreRoot);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var clerk = new Actor(Guid.CreateVersion7(), "事務(見本)", [UserRole.Office]);
        var saved = await scope.ServiceProvider.GetRequiredService<StoredDocumentService>().StoreAsync(upload, clerk);
        return saved.IsSuccess
            ? saved.Value.Id
            : throw new InvalidOperationException($"書類を保存できませんでした:{saved.Error.Message}");
    }

    /// <summary>
    /// 監査の記録を、記録の口(作業のまとまり)から、渡した中身のまま足す。筋書きの準備だけに使う
    /// (監査の記録の画面で、200件より多く当たったときの知らせを確かめるために、たくさんの記録を、業務の操作を通さずに置く)。
    /// 監査の記録は消せないので、足した記録は、筋書きのテストの終わりまで残る。ほかの筋書きとぶつからない日付と番号で足す。
    /// </summary>
    public async Task AddAuditLogsAsync(IReadOnlyList<AuditLog> logs)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddTonyaKitInfrastructure(_database.ConnectionString);
        await using var provider = services.BuildServiceProvider();

        await using var unitOfWork = provider.GetRequiredService<IUnitOfWorkFactory>().Begin();
        foreach (var log in logs)
        {
            unitOfWork.AuditLogs.Add(log);
        }

        var saved = await unitOfWork.SaveChangesAsync();
        if (saved.IsFailure)
        {
            throw new InvalidOperationException($"監査の記録を足せませんでした:{saved.Error.Message}");
        }
    }

    /// <summary>
    /// 開発の道具を、手順書と同じ命令で1回走らせ、道具が出した文を返す。
    /// DB・時計・書類の置き場所は、3つのアプリと同じものを渡す。失敗したら、記録をつけて例外にする。
    /// </summary>
    public Task<string> RunDevToolAsync(IReadOnlyList<string> arguments, string environmentName = "Development")
    {
        var environment = SharedEnvironment("DOTNET_ENVIRONMENT");
        environment["DOTNET_ENVIRONMENT"] = environmentName;
        return AppProcess.RunToEndAsync(
            arguments[0], RepositoryLayout.AssemblyPath("tools/TonyaKit.DevTools", "TonyaKit.DevTools"), arguments, environment);
    }

    /// <summary>
    /// 開発の道具の add-stock で、在庫を、調整の受け払いとして足す。S07の入荷の代わりに使う(入荷は期2)。
    /// 道具が出した文(足したあとの、その棚の在庫の数を含む)を返す。
    /// </summary>
    public Task<string> AddStockAsync(string productCode, int quantity) =>
        RunDevToolAsync(["add-stock", productCode, quantity.ToString(CultureInfo.InvariantCulture)]);

    /// <summary>新しいブラウザ(クッキーが空。ほかのものとは、クッキーを分ける)を開く。</summary>
    private async Task<IBrowserContext> NewContextAsync()
    {
        var browser = _browser ?? throw new InvalidOperationException("ブラウザが開いていません。");

        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            Locale = "ja-JP",
            TimezoneId = "Asia/Tokyo",
            ViewportSize = new ViewportSize { Width = 1100, Height = 800 },
        });
        context.SetDefaultTimeout(20_000);
        return context;
    }

    private static async Task SaveScreenshotAsync(IPage page, string name)
    {
        Directory.CreateDirectory(ArtifactsDirectory);
        await page.ScreenshotAsync(new PageScreenshotOptions
        {
            Path = Path.Combine(ArtifactsDirectory, $"{name}.png"),
            FullPage = true,
        });
    }

    /// <summary>
    /// 3つのアプリと開発の道具に、同じものを渡す環境変数。開発の環境で動かし、DBは、このテストのためのものにつなぐ。
    /// 時計は、同じファイルを渡しておく(ファイルが無い間は、本物の時計)。
    /// いくつもの集まりを1つの文で読む読み出しは、知らせではなく例外にして、見落としを見つける(DBつきのテストと同じ)。
    /// </summary>
    private Dictionary<string, string> SharedEnvironment(string environmentVariable) => new()
    {
        [environmentVariable] = "Development",
        ["ConnectionStrings__Default"] = _database.ConnectionString,
        [DevelopmentClock.EnvironmentVariable] = Clock.Path,

        // 書類のファイルは、開発の既定の場所ではなく、このテストの間だけのフォルダに置く
        [FileStoreSettings.EnvironmentVariable] = FileStoreRoot,
        [DatabaseSettings.ThrowOnMultipleCollectionIncludeEnvironmentVariable] = "true",
    };

    private async Task<AppProcess> StartAppAsync(string name, string project)
    {
        var app = await AppProcess.StartAsync(
            name, RepositoryLayout.AssemblyPath($"src/{project}", project), SharedEnvironment("ASPNETCORE_ENVIRONMENT"));

        lock (_apps)
        {
            _apps.Add(app);
        }

        return app;
    }
}

/// <summary>監査の記録の1件(何をしたか・だれがしたか・したあとの中身のJSON)。</summary>
public sealed record AuditRecord(string Action, string ActorName, string? After);

/// <summary>筋書きのテストは、同じ舞台(3つのアプリとDB)を使い、1本ずつ順番に走らせる。</summary>
[CollectionDefinition(Name)]
public sealed class ScenarioCollection : ICollectionFixture<ScenarioFixture>
{
    public const string Name = "筋書き";
}
