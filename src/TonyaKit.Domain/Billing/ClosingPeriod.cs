using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Billing;

/// <summary>
/// 締めの期間。締めの日と、期間の初めの日(前の月の締めの日の次の日)。
/// 例:20日締めで、締めの日が 2027/1/20 なら、2026/12/21〜2027/1/20。末日締めで 2027/1/31 なら、2027/1/1〜2027/1/31。
/// </summary>
public readonly record struct ClosingPeriod
{
    private ClosingPeriod(DateOnly start, DateOnly closingDate)
    {
        Start = start;
        ClosingDate = closingDate;
    }

    /// <summary>期間の初めの日(前の月の締めの日の次の日)。</summary>
    public DateOnly Start { get; }

    /// <summary>締めの日(期間の終わりの日)。</summary>
    public DateOnly ClosingDate { get; }

    /// <summary>締日と締めの日から、期間を作る。締めの日が、締日に合わなければ失敗。</summary>
    public static Result<ClosingPeriod> Of(DayOfMonth closingDay, DateOnly closingDate)
    {
        if (!closingDay.IsValid)
        {
            throw new ArgumentException("締日が、決まりに合いません。", nameof(closingDay));
        }

        if (closingDay.In(closingDate.Year, closingDate.Month) != closingDate)
        {
            return BillingErrors.InvalidClosingDate;
        }

        var previousMonth = FirstOfMonth(closingDate).AddMonths(-1);
        var previous = closingDay.In(previousMonth.Year, previousMonth.Month);
        return new ClosingPeriod(previous.AddDays(1), closingDate);
    }

    /// <summary>その日までに来た(その日を含む)、いちばん新しい締めの日の期間。</summary>
    public static ClosingPeriod LatestUpTo(DayOfMonth closingDay, DateOnly today)
    {
        var closingDate = closingDay.In(today.Year, today.Month);
        if (closingDate > today)
        {
            var previousMonth = FirstOfMonth(today).AddMonths(-1);
            closingDate = closingDay.In(previousMonth.Year, previousMonth.Month);
        }

        return Of(closingDay, closingDate).Value;
    }

    /// <summary>
    /// その日より後に来る、いちばん近い締めの日(その日を含まない)。締めの日の当日は、次の月の締めの日になる
    /// (当日の締めは、<see cref="LatestUpTo"/> の側で、もう来た締めとして扱う)。
    /// 例:20日締めで、2027/1/19 なら 2027/1/20、2027/1/20 なら 2027/2/20。末日締めで、2027/1/31 なら 2027/2/28。
    /// </summary>
    public static DateOnly NextClosingDateAfter(DayOfMonth closingDay, DateOnly today)
    {
        if (!closingDay.IsValid)
        {
            throw new ArgumentException("締日が、決まりに合いません。", nameof(closingDay));
        }

        var closingDate = closingDay.In(today.Year, today.Month);
        if (closingDate <= today)
        {
            var nextMonth = FirstOfMonth(today).AddMonths(1);
            closingDate = closingDay.In(nextMonth.Year, nextMonth.Month);
        }

        return closingDate;
    }

    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);
}
