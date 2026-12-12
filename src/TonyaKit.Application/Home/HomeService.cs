using TonyaKit.Domain;

namespace TonyaKit.Application.Home;

/// <summary>
/// ホームのユースケース(事務のアプリの最初の画面が使う)。読むだけ。
/// 今日は、会社の時計の、日本時間の日付(受注の日・締めの日と同じ決め方)。
/// 見るのは、役を見ない(事務のアプリに入れる役ならだれでも。アプリに入れるかは、ログインと画面が確かめる)。
/// </summary>
public sealed class HomeService(IHomeQueries queries, TimeProvider clock)
{
    /// <summary>ホームに出すもの(今日の受注・出荷待ち・在庫切れ・締めの予定)を、同じ時点の中身で読む。</summary>
    public Task<HomeOverview> ReadAsync(CancellationToken cancellationToken = default) =>
        queries.ReadAsync(JapanCalendar.DateOf(clock.GetUtcNow()), cancellationToken);
}
