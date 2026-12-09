namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 回収の期日。締めの日(都度請求は、請求の日)の月から数えて、何か月あと(MonthsAfter)の、何日(Day)に入金してもらうか。
/// 例:翌月の末日 = (1, 末日)。20日締め・当月の末日 = (0, 末日)。
/// </summary>
public sealed record CollectionDue(int MonthsAfter, DayOfMonth Day)
{
    /// <summary>いちばん先の月(12か月あと)。</summary>
    public const int MaxMonthsAfter = 12;

    /// <summary>翌月の末日。</summary>
    public static CollectionDue EndOfNextMonth { get; } = new(1, DayOfMonth.EndOfMonth);

    /// <summary>
    /// 回収の期日の日付。もとの日(締め請求は締めの日、都度請求は請求の日)の月から、<see cref="MonthsAfter"/> か月あとの <see cref="Day"/>。
    /// 例:翌月の末日で、もとの日が 2027/1/20 なら 2027/2/28。
    /// </summary>
    public DateOnly DueDateFrom(DateOnly baseDate)
    {
        var month = new DateOnly(baseDate.Year, baseDate.Month, 1).AddMonths(MonthsAfter);
        return Day.In(month.Year, month.Month);
    }

    public override string ToString()
    {
        var month = MonthsAfter switch
        {
            0 => "当月",
            1 => "翌月",
            2 => "翌々月",
            _ => $"{MonthsAfter}か月あと",
        };
        return $"{month}の{Day}";
    }
}
