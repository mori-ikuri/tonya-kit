using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TonyaKit.Application;
using TonyaKit.Application.Auth;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Application.Tax;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.Clock;
using TonyaKit.Infrastructure.Persistence;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// DBと、Application の口の実装を登録する。
    /// 接続先は、構成の ConnectionStrings:Default から取る。
    /// 開発の環境で設定がなければ、開発用の既定の値(<see cref="DevelopmentDefaults.ConnectionString"/>)を使う。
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
        return services.AddTonyaKitInfrastructure(connectionString);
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

    /// <summary>DBと、Application の口の実装を登録する(接続先を、じかに渡す形)。</summary>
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
        services.AddSingleton<IMasterDataQueries, MasterDataQueries>();
        services.AddSingleton<ITaxRateQueries, TaxRateQueries>();
        services.AddSingleton<IDocumentNumberSequence, DocumentNumberSequence>();
        services.AddSingleton<IPartnerDirectory, PartnerDirectory>();

        services.AddScoped<SampleDataSeeder>();
        services.AddScoped<IDatabasePreparer, DatabasePreparer>();

        return services;
    }

    /// <summary>
    /// ログイン(クッキー)を登録する。3つのアプリが使う。先に AddTonyaKitInfrastructure を呼んでおく。
    /// localhost では、ポートが違ってもクッキーが混ざるので、クッキーの名前をアプリごとに変える。
    /// ログインしていない人はログインの画面へ、ログインしているが役の足りない人は「開けません」の画面へ送る。
    /// </summary>
    public static IServiceCollection AddTonyaKitSignIn(
        this IServiceCollection services, string cookieName, string loginPath, string accessDeniedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cookieName);
        ArgumentException.ThrowIfNullOrWhiteSpace(loginPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(accessDeniedPath);

        // ログインのクッキーだけを使う(外部のログインや二要素認証のクッキーは、作らないので登録しない)
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddApplicationCookie()
            .Configure(options =>
            {
                options.Cookie.Name = cookieName;
                options.LoginPath = loginPath;
                options.AccessDeniedPath = accessDeniedPath;
            });

        new IdentityBuilder(typeof(AppUser), typeof(IdentityRole<Guid>), services)
            .AddSignInManager();

        services.AddScoped<ISignInService, SignInService>();

        return services;
    }
}
