using Microsoft.AspNetCore.Identity;

namespace TonyaKit.Infrastructure.Auth;

/// <summary>利用者。ASP.NET Core Identity の利用者に、表示名と、得意先との結びつきを足したもの。</summary>
internal sealed class AppUser : IdentityUser<Guid>
{
    /// <summary>画面に出す名前。</summary>
    public string DisplayName { get; set; } = "";

    /// <summary>取引先の利用者が結びつく得意先。社内の利用者は null。</summary>
    public Guid? CustomerId { get; set; }
}
