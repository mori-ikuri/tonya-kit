using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using TonyaKit.Domain.Auth;

namespace TonyaKit.Web.Shared;

public static class WebServiceCollectionExtensions
{
    /// <summary>3つのアプリに共通の、画面まわりの登録。</summary>
    public static IServiceCollection AddTonyaKitWeb(this IServiceCollection services, AppProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        services.AddSingleton(profile);
        services.AddScoped<CompanyProfileNotifier>();
        services.AddCascadingAuthenticationState();

        // [Authorize] のついた画面は、そのアプリを使える役の利用者だけを通す。
        // (ログインのときにも役を確かめるが、画面の側でも確かめる)
        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireRole(AppAccess.RolesFor(profile.Kind))
                .Build();
        });

        services.AddAntiforgery(options => options.Cookie.Name = profile.AntiforgeryCookieName);

        return services;
    }
}
