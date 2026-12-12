using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Application.Auth;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Application.Home;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Application.Sales;
using TonyaKit.Application.Tax;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.Billing;
using TonyaKit.Infrastructure.Clock;
using TonyaKit.Infrastructure.Files;
using TonyaKit.Infrastructure.OrderIntake;
using TonyaKit.Infrastructure.Persistence;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// DBと、Application の口の実装を登録する。
    /// 接続先は、構成の ConnectionStrings:Default から取る。
    /// 開発の環境で設定がなければ、開発用の既定の値(<see cref="DevelopmentDefaults.ConnectionString"/>)を使う。
    /// 時計と、書類のファイルの置き場所も、構成から登録する。
    /// 構成の Database:ThrowOnMultipleCollectionInclude が true のときだけ、いくつもの集まりを1つの文で読む読み出しを、
    /// 例外にする(筋書きのテストが渡す。<see cref="DatabaseSettings"/>)。無いときと false のときは、いままでどおり知らせのまま。
    /// </summary>
    public static IServiceCollection AddTonyaKitInfrastructure(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var connectionString = configuration.GetConnectionString("Default");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "DBの接続先がありません。構成の ConnectionStrings:Default(環境変数なら ConnectionStrings__Default)で渡してください。");
            }

            connectionString = DevelopmentDefaults.ConnectionString;
        }

        services.AddTonyaKitClock(configuration, environment);
        services.AddTonyaKitFileStore(configuration, environment);
        services.AddTonyaKitInfrastructure(connectionString);

        if (configuration.GetValue<bool>(DatabaseSettings.ThrowOnMultipleCollectionIncludeKey))
        {
            // DbContext の作り手(AddDbContextFactory)の設定は、ずっと1つ(Singleton)なので、足す設定も Singleton にする
            services.ConfigureDbContext<TonyaKitDbContext>(
                options => options.ThrowOnMultipleCollectionInclude(), ServiceLifetime.Singleton);
        }

        return services;
    }

    /// <summary>
    /// 書類のファイルの置き場所(<see cref="IFileStore"/>)を、構成の FileStore:Root から登録する。
    /// 開発の環境で構成が無ければ、git に入らない既定の場所(<see cref="DevelopmentDefaults.FileStoreRoot"/>)を使う。
    /// 開発の環境のほかでは、構成が要る(無ければ、起動のときに止める)。
    /// </summary>
    public static IServiceCollection AddTonyaKitFileStore(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var root = configuration[FileStoreSettings.ConfigurationKey];
        if (string.IsNullOrWhiteSpace(root))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    "書類のファイルの置き場所がありません。構成の FileStore:Root(環境変数なら FileStore__Root)で渡してください。");
            }

            root = DevelopmentDefaults.FileStoreRoot;
        }

        return services.AddTonyaKitFileStore(root);
    }

    /// <summary>書類のファイルを、手元のフォルダに置く(置き場所を、じかに渡す形)。フォルダは、初めて置くときに作る。</summary>
    public static IServiceCollection AddTonyaKitFileStore(this IServiceCollection services, string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        services.Replace(ServiceDescriptor.Singleton<IFileStore>(new LocalFileStore(Path.GetFullPath(root))));
        return services;
    }

    /// <summary>
    /// 今の時刻を返す時計(TimeProvider)を登録する。ふつうは本物の時計。
    /// 開発の環境で、構成の Clock:File にファイルの場所があるときだけ、そのファイルの日時を返す時計に差し替える
    /// (<see cref="DevelopmentClock"/>)。開発の環境のほかでは、構成があっても差し替えない(本番で時刻を偽れないようにするため)。
    /// すでに登録してある時計(Application が入れる本物の時計)も、差し替える。
    /// </summary>
    public static IServiceCollection AddTonyaKitClock(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var file = configuration[DevelopmentClock.ConfigurationKey];
        if (environment.IsDevelopment() && !string.IsNullOrWhiteSpace(file))
        {
            services.Replace(ServiceDescriptor.Singleton<TimeProvider>(
                new FileTimeProvider(Path.GetFullPath(file), TimeProvider.System)));
        }
        else
        {
            services.TryAddSingleton(TimeProvider.System);
        }

        return services;
    }

    /// <summary>
    /// DBと、Application の口の実装を登録する(接続先を、じかに渡す形)。
    /// 書類のファイルの置き場所は、別に <see cref="AddTonyaKitFileStore(IServiceCollection, string)"/> で登録する。
    /// </summary>
    public static IServiceCollection AddTonyaKitInfrastructure(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // 画面(Blazor)は1つの接続が長く続くので、ユースケースごとに DbContext を作って捨てる
        services.AddDbContextFactory<TonyaKitDbContext>(options => options.UseTonyaKitNpgsql(connectionString));

        services.AddIdentityCore<AppUser>()
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<TonyaKitDbContext>()
            .AddClaimsPrincipalFactory<AppUserClaimsPrincipalFactory>();

        services.AddSingleton<IUnitOfWorkFactory, EfUnitOfWorkFactory>();
        services.AddSingleton<ISalesOrderQueries, SalesOrderQueries>();
        services.AddSingleton<IShipmentQueries, ShipmentQueries>();
        services.AddSingleton<ISaleQueries, SaleQueries>();
        services.AddSingleton<IMasterDataQueries, MasterDataQueries>();
        services.AddSingleton<ITaxRateQueries, TaxRateQueries>();
        services.AddSingleton<IStoredDocumentQueries, StoredDocumentQueries>();
        services.AddSingleton<IInvoiceQueries, InvoiceQueries>();
        services.AddSingleton<ICustomerPaymentQueries, CustomerPaymentQueries>();
        services.AddSingleton<IOrderIntakeQueries, OrderIntakeQueries>();
        services.AddSingleton<IAuditLogQueries, AuditLogQueries>();
        services.AddSingleton<IHomeQueries, HomeQueries>();
        services.AddSingleton<IInvoiceRenderer, HtmlInvoiceRenderer>();
        services.AddSingleton<IDocumentNumberSequence, DocumentNumberSequence>();
        services.AddSingleton<IPartnerDirectory, PartnerDirectory>();

        // 注文書の読み取り役。既定は、見本の読み取り役(鍵なしで動く。答えは、アプリに埋め込んだ JSON を、初めて使うときに1回読む)。
        // 本物の読み取り役(AIのAPIを呼ぶ)は、期4でつなぐかを決める
        services.AddSingleton<IOrderDocumentReader>(
            _ => new SampleOrderDocumentReader(SampleOrderDocumentReader.LoadEmbeddedAnswers()));

        services.AddScoped<SampleDataSeeder>();
        services.AddScoped<IDatabasePreparer, DatabasePreparer>();

        return services;
    }

    /// <summary>
    /// ログイン(クッキー)を登録する。3つのアプリが使う。先に AddTonyaKitInfrastructure を呼んでおく。
    /// localhost では、ポートが違ってもクッキーが混ざるので、クッキーの名前をアプリごとに変える。
    /// ログインしていない人はログインの画面へ、ログインしているが役の足りない人は「開けません」の画面へ送る。
    /// 時計が、ログインした時刻より前に戻ったときは、そのログインを切る(<see cref="SignOutIfClockMovedBackAsync"/>)。
    /// </summary>
    public static IServiceCollection AddTonyaKitSignIn(
        this IServiceCollection services, string cookieName, string loginPath, string accessDeniedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cookieName);
        ArgumentException.ThrowIfNullOrWhiteSpace(loginPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessDeniedPath);

        // ログインのクッキーだけを使う(外部のログインや二要素認証のクッキーは、作らないので登録しない)
        var authentication = services.AddAuthentication(IdentityConstants.ApplicationScheme);
        authentication.AddApplicationCookie()
            .Configure(options =>
            {
                options.Cookie.Name = cookieName;
                options.LoginPath = loginPath;
                options.AccessDeniedPath = accessDeniedPath;

                // Identity のログインの確かめ(SecurityStampValidator)の前に、時計がログインより前に戻っていないかを見る
                var validateSecurityStamp = options.Events.OnValidatePrincipal;
                options.Events.OnValidatePrincipal = async context =>
                {
                    if (!await SignOutIfClockMovedBackAsync(context))
                    {
                        await validateSecurityStamp(context);
                    }
                };
            });

        // ただし、二要素認証の「この端末を覚えておく」の仕組みは、名前だけ登録する(このクッキーは作らない)。
        // Identity のログインの確かめ(SecurityStampValidator)は、利用者がもういない・利用者の印が変わったと分かったとき
        // (DBを作り直したあとに、前のログインのクッキーで開いたときなど)、ログインのクッキーと、この仕組みの両方からサインアウトする。
        // この仕組みが無いと、そこで例外になり、ログインの画面ではなく、エラーの画面になるため
        authentication.AddTwoFactorRememberMeCookie()
            .Configure(options => options.Cookie.Name = cookieName + ".TwoFactorRememberMe");

        new IdentityBuilder(typeof(AppUser), typeof(IdentityRole<Guid>), services)
            .AddSignInManager();

        services.AddScoped<ISignInService, SignInService>();

        return services;
    }

    /// <summary>
    /// 時計が、ログインした時刻(ログインのクッキーを出した時刻)より前に戻っていたら、そのログインを切って(クッキーを消して)、
    /// true を返す。開発の環境で、時計のファイルを前の日時に書き換えたとき(DBを作り直して、筋書きを前の日付からやり直すときなど)に起きる。
    /// Identity のログインの確かめは、ログインから過ぎた時間が負だと確かめないので、切らないと、作り直したDBにもういない利用者の
    /// ログインのまま使えてしまう。本物の時計では、時計が戻らないかぎり起きない(起きたときは、ログインし直すだけ)。
    /// </summary>
    private static async Task<bool> SignOutIfClockMovedBackAsync(CookieValidatePrincipalContext context)
    {
        // クッキーの期限と同じ時計(開発の環境で、時計のファイルがあれば、その時計)で比べる
        var now = (context.Options.TimeProvider ?? TimeProvider.System).GetUtcNow();
        if (context.Properties.IssuedUtc is not { } issuedAt || issuedAt <= now)
        {
            return false;
        }

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
        return true;
    }
}
