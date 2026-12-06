using TonyaKit.Domain.Auth;

namespace TonyaKit.Domain.Tests.Auth;

/// <summary>どの役が、どのアプリを使えるか。</summary>
public class AppAccessTests
{
    [Theory(DisplayName = "役ごとに、使えるアプリが決まっている")]
    [InlineData(UserRole.Office, AppKind.Office, true)]
    [InlineData(UserRole.Accounting, AppKind.Office, true)]
    [InlineData(UserRole.Sales, AppKind.Office, true)]
    [InlineData(UserRole.Admin, AppKind.Office, true)]
    [InlineData(UserRole.Warehouse, AppKind.Office, false)]
    [InlineData(UserRole.Partner, AppKind.Office, false)]
    [InlineData(UserRole.Warehouse, AppKind.Warehouse, true)]
    [InlineData(UserRole.Office, AppKind.Warehouse, false)]
    [InlineData(UserRole.Admin, AppKind.Warehouse, false)]
    [InlineData(UserRole.Partner, AppKind.Warehouse, false)]
    [InlineData(UserRole.Partner, AppKind.Portal, true)]
    [InlineData(UserRole.Office, AppKind.Portal, false)]
    [InlineData(UserRole.Admin, AppKind.Portal, false)]
    [InlineData(UserRole.Warehouse, AppKind.Portal, false)]
    public void CanUse_ByRole(string role, AppKind app, bool expected)
    {
        Assert.Equal(expected, AppAccess.CanUse(app, [role]));
    }

    [Fact(DisplayName = "役のない利用者は、どのアプリも使えない")]
    public void CanUse_WithoutRoles_IsFalse()
    {
        foreach (var app in Enum.GetValues<AppKind>())
        {
            Assert.False(AppAccess.CanUse(app, []));
        }
    }

    [Fact(DisplayName = "役をいくつか持つ利用者は、どれか1つが合えば使える")]
    public void CanUse_WithSeveralRoles_IsTrueWhenAnyMatches()
    {
        Assert.True(AppAccess.CanUse(AppKind.Office, [UserRole.Warehouse, UserRole.Sales]));
    }

    [Fact(DisplayName = "どの役も、使えるアプリが1つだけある")]
    public void EveryRole_BelongsToExactlyOneApp()
    {
        foreach (var role in UserRole.All)
        {
            var apps = Enum.GetValues<AppKind>().Count(app => AppAccess.CanUse(app, [role]));
            Assert.Equal(1, apps);
        }
    }
}
