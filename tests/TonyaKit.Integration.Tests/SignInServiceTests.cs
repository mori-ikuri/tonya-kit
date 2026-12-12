using TonyaKit.Application;
using TonyaKit.Application.Auth;
using TonyaKit.Domain.Auth;
using TonyaKit.Infrastructure;
using TonyaKit.Infrastructure.Auth;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// ログインの入口(SignInService)。画面とログインのクッキーは、筋書きのテスト(SignInTests)で確かめる。
/// ここでは、Identity に名前を渡す前の守り(長すぎる利用者名。docs/phase-1.md 1-4 の「1-3のレビューから」)を、入口をじかに呼んで確かめる。
/// ランタイム 10.0.16 から、ASCII でない文字を含む、256 文字より長い名前は、Identity の名前の正規化で例外になる。
/// 境目(前後の空白を除いて 256 文字ちょうど)の名前が Identity に渡ることは、倉庫の役だけを持つ 256 文字の名前の利用者で、
/// 結果(このアプリを使えない)の違いで確かめる(1-4。確かめ役の指摘から)。
/// 長すぎる名前を Identity に渡していないことは、利用者を探す文をDBに打っていないことで確かめる
/// (英字だけの長い名前は、渡っても、その利用者はいないので、結果では見分けられないため)。
/// </summary>
public sealed class SignInServiceTests : IAsyncLifetime
{
    private readonly TestApp _app = new(
        configureServices: services => services.AddTonyaKitSignIn("tonyakit-test", "/login", "/access-denied"));

    private ISignInService SignIn => _app.Get<ISignInService>();

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    public static TheoryData<string, string> TooLongUserNames => new()
    {
        { "ひらがな 257 文字", new string('あ', 257) },
        { "英字 300 文字", new string('a', 300) },
        { "前後の空白を除いても 257 文字(英字 256 文字と、ひらがな 1 文字)", "  " + new string('a', 256) + "あ  " },
    };

    [Theory(DisplayName = "前後の空白を除いて 256 文字より長い利用者名は、Identity に渡す前に「利用者名かパスワードが違います。」になる(例外にならない。利用者を探す文も、DBに打たない)")]
    [MemberData(nameof(TooLongUserNames))]
    public async Task Too_long_user_name_is_rejected_before_identity(string label, string userName)
    {
        var (result, statements) = await _app.Sql.RecordAsync(
            () => SignIn.SignInAsync(userName, SampleAccounts.Password, AppKind.Office));

        Assert.True(result.IsFailure, label);
        Assert.Equal(ApplicationErrors.InvalidCredentials, result.Error);

        // 英字だけの長い名前は、Identity に渡っても、その利用者はいないので、同じ失敗になる。
        // 渡していないことは、利用者を探す文を打っていないことで見分ける(渡ると打つ。下の境目の確かめ)
        Assert.Empty(statements);
    }

    [Fact(DisplayName = "前後の空白を除いて 256 文字ちょうどの利用者名(境目)は、Identity に渡る:倉庫の役だけを持つ、256 文字の英字の名前の利用者が、正しいパスワードで事務のアプリに入ろうとすると、「利用者名かパスワードが違います。」ではなく「この利用者は、このアプリを使えません。」になる")]
    public async Task User_name_of_the_maximum_length_reaches_identity()
    {
        // 「このアプリを使えません」になるのは、Identity で利用者を見つけ、パスワードと役まで見たときだけ
        // (Identity に渡す前に断ると、「利用者名かパスワードが違います。」になる)
        var userName = new string('a', 256);
        await CreateWarehouseUserAsync(userName);

        foreach (var input in new[] { userName, " " + userName + " " })
        {
            var (result, statements) = await _app.Sql.RecordAsync(
                () => SignIn.SignInAsync(input, SampleAccounts.Password, AppKind.Office));

            Assert.Equal(ApplicationErrors.AppNotAllowed, result.Error);

            // Identity に渡ると、利用者を探す文をDBに打つ(上の、長すぎる名前で文を打たないことの確かめが、空振りでないことも示す)
            Assert.NotEmpty(statements);
        }
    }

    [Fact(DisplayName = "ASCII でない文字の、前後の空白を除いて 256 文字ちょうどの利用者名も、例外にならない(ランタイムの名前の正規化が断るのは、256 文字より長い名前。その利用者はいないので、「利用者名かパスワードが違います。」になる)")]
    public async Task Non_ascii_user_name_of_the_maximum_length_does_not_throw()
    {
        foreach (var userName in new[] { new string('あ', 256), " " + new string('あ', 256) + " " })
        {
            var result = await SignIn.SignInAsync(userName, SampleAccounts.Password, AppKind.Office);

            Assert.Equal(ApplicationErrors.InvalidCredentials, result.Error);
        }
    }

    [Fact(DisplayName = "ふつうの長さの利用者名は、これまでどおり Identity に渡り、パスワードと役で確かめる(前後の空白は除く)")]
    public async Task Ordinary_user_name_still_reaches_identity()
    {
        // パスワードは合っているが、倉庫の利用者は、事務のアプリを使えない(Identity で利用者を見つけて、役まで見たから分かる)
        var wrongApp = await SignIn.SignInAsync($"  {SampleAccounts.Warehouse}  ", SampleAccounts.Password, AppKind.Office);
        var wrongPassword = await SignIn.SignInAsync(SampleAccounts.Office, "chigau-password", AppKind.Office);

        Assert.Equal(ApplicationErrors.AppNotAllowed, wrongApp.Error);
        Assert.Equal(ApplicationErrors.InvalidCredentials, wrongPassword.Error);
    }

    /// <summary>倉庫の役だけを持つ利用者を作る(パスワードは、見本の利用者と同じ)。</summary>
    private async Task CreateWarehouseUserAsync(string userName)
    {
        var user = new AppUser { Id = Guid.CreateVersion7(), UserName = userName, DisplayName = "倉庫(長い名前)" };

        var created = await _app.Users.CreateAsync(user, SampleAccounts.Password);
        Assert.True(created.Succeeded, created.ToString());
        var added = await _app.Users.AddToRoleAsync(user, UserRole.Warehouse);
        Assert.True(added.Succeeded, added.ToString());
    }
}
