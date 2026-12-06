using System.Security.Claims;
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
}
