using TonyaKit.Domain;
using TonyaKit.Domain.Auth;

namespace TonyaKit.Application.Auth;

/// <summary>ログインとログアウトの口。期0では、この2つだけ。</summary>
public interface ISignInService
{
    /// <summary>
    /// 利用者名とパスワードでログインする。
    /// そのアプリを使えない役の利用者は、パスワードが合っていても入れない。
    /// </summary>
    Task<Result> SignInAsync(string userName, string password, AppKind app, CancellationToken cancellationToken = default);

    Task SignOutAsync();
}
