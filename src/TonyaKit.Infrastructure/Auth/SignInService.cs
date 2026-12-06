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
    public async Task<Result> SignInAsync(
        string userName, string password, AppKind app, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
        {
            return ApplicationErrors.InvalidCredentials;
        }

        // 利用者がいないときと、パスワードが違うときは、同じ失敗を返す(どちらかを外に教えない)
        var user = await userManager.FindByNameAsync(userName.Trim());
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
