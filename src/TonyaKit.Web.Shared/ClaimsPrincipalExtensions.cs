using System.Security.Claims;
using TonyaKit.Application;
using TonyaKit.Application.Auth;

namespace TonyaKit.Web.Shared;

public static class ClaimsPrincipalExtensions
{
    /// <summary>ログインしている利用者の Id。分からなければ null。</summary>
    public static Guid? FindUserId(this ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    /// <summary>画面に出す、利用者の名前。なければ、利用者名を返す。</summary>
    public static string DisplayName(this ClaimsPrincipal user) =>
        user.FindFirstValue(AppClaimTypes.DisplayName) is { Length: > 0 } displayName
            ? displayName
            : user.Identity?.Name ?? "";

    /// <summary>
    /// ログインしている利用者を、ユースケースに渡す「操作をする人」にする(権限の確かめと、監査の記録の「だれが」に使う)。
    /// ログインしていないときは、画面のまちがい(ログインが要る画面からだけ呼ぶ)なので、例外にする。
    /// </summary>
    public static Actor ToActor(this ClaimsPrincipal user)
    {
        var userId = user.FindUserId()
            ?? throw new InvalidOperationException("ログインしている利用者が分かりません。ログインが要る画面から呼んでください。");
        var roles = user.FindAll(ClaimTypes.Role).Select(claim => claim.Value).ToList();
        return new Actor(userId, user.DisplayName(), roles);
    }
}
