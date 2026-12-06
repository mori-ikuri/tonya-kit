namespace TonyaKit.Domain;

/// <summary>
/// 業務の日付の決まり。受注日・出荷日などは、日本時間の日付で持つ。
/// 日本には夏時間がないので、UTCに9時間を足して日付を出す。
/// </summary>
public static class JapanCalendar
{
    private static readonly TimeSpan JapanOffset = TimeSpan.FromHours(9);

    /// <summary>その時刻の、日本時間での日付。</summary>
    public static DateOnly DateOf(DateTimeOffset instant) =>
        DateOnly.FromDateTime(instant.ToOffset(JapanOffset).DateTime);
}
