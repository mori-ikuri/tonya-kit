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

    /// <summary>
    /// その日付の始まり(日本時間の0時ちょうど)の時刻。保存した時刻(UTC)とそのまま比べられるように、UTC で返す。
    /// 日本時間での日付が date になる時刻は、StartOf(date) から、StartOf(date の次の日) の手前まで(<see cref="DateOf"/> の逆)。
    /// 0001年1月1日の始まりは、UTC では表せない(その前の日の15時になる)ので、例外になる。
    /// </summary>
    public static DateTimeOffset StartOf(DateOnly date) =>
        new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), JapanOffset).ToUniversalTime();
}
