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
