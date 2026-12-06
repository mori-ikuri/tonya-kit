using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using TonyaKit.Application.Auth;

namespace TonyaKit.Web.Shared;

public static class WebApplicationExtensions
{
    /// <summary>3つのアプリに共通の、リクエストの通り道。</summary>
    public static WebApplication UseTonyaKitWeb(this WebApplication app)
    {
        // 開発とテストは http で動かす(証明書の準備を要らなくするため)。それ以外では https に寄せる
        var development = app.Environment.IsDevelopment();

        if (!development)
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
            app.UseHsts();
        }

        app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

        if (!development)
        {
            app.UseHttpsRedirection();
        }

        app.UseAntiforgery();

        return app;
    }

    /// <summary>ログアウトの口。ログインは画面(Login.razor)が受け持つ。</summary>
    public static IEndpointRouteBuilder MapTonyaKitSignOut(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(AppRoutes.Logout, async (HttpContext context, IAntiforgery antiforgery, ISignInService signIn) =>
        {
            // よそのサイトから勝手にログアウトさせられないように、フォームのしるしを確かめる
            if (!await antiforgery.IsRequestValidAsync(context))
            {
                return Results.BadRequest();
            }

            await signIn.SignOutAsync();
            return Results.LocalRedirect(AppRoutes.Login);
        });

        return endpoints;
    }
}
