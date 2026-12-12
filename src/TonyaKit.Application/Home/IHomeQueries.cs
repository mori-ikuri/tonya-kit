namespace TonyaKit.Application.Home;

/// <summary>ホームに出すものを読み出す口。</summary>
public interface IHomeQueries
{
    /// <summary>
    /// <paramref name="today"/>(日本時間の日付)の、ホームに出すもの(今日の受注・出荷待ちの件数・在庫切れ・締めの予定)。
    /// どの欄も、同じ時点の中身で読む(読んでいる途中の、ほかの人の保存は混ざらない)。
    /// </summary>
    Task<HomeOverview> ReadAsync(DateOnly today, CancellationToken cancellationToken = default);
}
