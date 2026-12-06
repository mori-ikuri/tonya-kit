using Microsoft.Playwright;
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
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    /// <summary>うまくいかなかったときに見るもの(画面の写しと、アプリの記録)の置き場所。</summary>
    public static string ArtifactsDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "scenario-artifacts");

    public string OfficeUrl { get; private set; } = "";

    public string WarehouseUrl { get; private set; } = "";

    public string PortalUrl { get; private set; } = "";

    public async Task InitializeAsync()
    {
        try
        {
            // DBの準備は、手順書と同じ命令(prepare-db)で行う
            await AppProcess.RunToEndAsync(
                "prepare-db",
                RepositoryLayout.AssemblyPath("tools/TonyaKit.DevTools", "TonyaKit.DevTools"),
                ["prepare-db"],
                new Dictionary<string, string>
                {
                    ["DOTNET_ENVIRONMENT"] = "Development",
                    ["ConnectionStrings__Default"] = _database.ConnectionString,
                });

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
            await File.WriteAllTextAsync(Path.Combine(ArtifactsDirectory, $"{app.Name}.log"), app.Log);
        }

        _apps.Clear();
        await _database.DisposeAsync();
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
    }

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

    private async Task<AppProcess> StartAppAsync(string name, string project)
    {
        var app = await AppProcess.StartAsync(
            name, RepositoryLayout.AssemblyPath($"src/{project}", project), _database.ConnectionString);

        lock (_apps)
        {
            _apps.Add(app);
        }

        return app;
    }
}

/// <summary>筋書きのテストは、同じ舞台(3つのアプリとDB)を使い、1本ずつ順番に走らせる。</summary>
[CollectionDefinition(Name)]
public sealed class ScenarioCollection : ICollectionFixture<ScenarioFixture>
{
    public const string Name = "筋書き";
}
