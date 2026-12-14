using Microsoft.AspNetCore.Identity;
using TonyaKit.Application;
using TonyaKit.Application.Auth;
using TonyaKit.Domain;
using TonyaKit.Domain.Auth;

namespace TonyaKit.Infrastructure.Auth;

/// <summary>ASP.NET Core Identity を使った、ログインとログアウト。</summary>
internal sealed class SignInService(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager) : ISignInService
{
    /// <summary>
    /// 利用者名の長さの上限(前後の空白を除いた長さ。string.Length なので、UTF-16 の数で数える)。
    /// これより長い名前は、Identity に渡す前に「利用者名かパスワードが違います。」にする。
    /// ランタイム 10.0.16 から、Identity の名前の正規化(UpperInvariantLookupNormalizer)の直しで、
    /// ASCII でない文字を含む、256 文字より長い名前は、正規化のところで断られる(例外になる)。
    /// そのまま渡すと、ログインの画面がエラーの画面になるため、ここで先に断る。
    /// 利用者名の列(users.user_name)も 256 文字までなので、これより長い名前の利用者はいない(ログインできる人は変わらない)。
    /// </summary>
    internal const int MaxUserNameLength = 256;

    public async Task<Result> SignInAsync(
        string userName, string password, AppKind app, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
        {
            return ApplicationErrors.InvalidCredentials;
        }

        // 長すぎる名前も、空白のときと同じ失敗にする(Identity には渡さない。上の MaxUserNameLength)
        var trimmedUserName = userName.Trim();
        if (trimmedUserName.Length > MaxUserNameLength)
        {
            return ApplicationErrors.InvalidCredentials;
        }

        // 利用者がいないときと、パスワードが違うときは、同じ失敗を返す(どちらかを外に教えない)
        var user = await userManager.FindByNameAsync(trimmedUserName);
        if (user is null)
        {
            return ApplicationErrors.InvalidCredentials;
        }

        var checkedPassword = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (checkedPassword.IsLockedOut)
        {
            return ApplicationErrors.LockedOut;
        }

        if (!checkedPassword.Succeeded)
        {
            return ApplicationErrors.InvalidCredentials;
        }

        var roles = await userManager.GetRolesAsync(user);
        if (!AppAccess.CanUse(app, roles))
        {
            return ApplicationErrors.AppNotAllowed;
        }

        // ブラウザを閉じたら切れるクッキーにする
        await signInManager.SignInAsync(user, isPersistent: false);
        return Result.Success();
    }

    public Task SignOutAsync() => signInManager.SignOutAsync();
}
