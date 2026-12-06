using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TonyaKit.Application;
using TonyaKit.Application.Auth;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Infrastructure.Auth;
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

        return services.AddTonyaKitInfrastructure(connectionString);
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
        services.AddSingleton<IDocumentNumberSequence, DocumentNumberSequence>();
        services.AddSingleton<IPartnerDirectory, PartnerDirectory>();

        services.AddScoped<SampleDataSeeder>();
        services.AddScoped<IDatabasePreparer, DatabasePreparer>();

        return services;
    }

    /// <summary>
    /// ログイン(クッキー)を登録する。3つのアプリが使う。先に AddTonyaKitInfrastructure を呼んでおく。
    /// localhost では、ポートが違ってもクッキーが混ざるので、クッキーの名前をアプリごとに変える。
    /// </summary>
    public static IServiceCollection AddTonyaKitSignIn(this IServiceCollection services, string cookieName, string loginPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cookieName);
        ArgumentException.ThrowIfNullOrWhiteSpace(loginPath);

        // ログインのクッキーだけを使う(外部のログインや二要素認証のクッキーは、作らないので登録しない)
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddApplicationCookie()
            .Configure(options =>
            {
                options.Cookie.Name = cookieName;
                options.LoginPath = loginPath;
                options.AccessDeniedPath = loginPath;
            });

        new IdentityBuilder(typeof(AppUser), typeof(IdentityRole<Guid>), services)
            .AddSignInManager();

        services.AddScoped<ISignInService, SignInService>();

        return services;
    }
}
