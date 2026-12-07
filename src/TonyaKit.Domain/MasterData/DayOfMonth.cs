namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 月の中の日。1〜28日か、末日。締日と回収の期日に使う(29〜31日は無い月があるので、末日で表す)。
/// 保存するときの値は、1〜28 か、末日の 31(どの月でも、その月の日数で止めると末日になる)。
/// </summary>
public readonly record struct DayOfMonth
{
    /// <summary>日で決められる、いちばん後の日。</summary>
    public const int LastFixedDay = 28;

    /// <summary>末日を表す、保存するときの値。</summary>
    public const int EndOfMonthValue = 31;

    private DayOfMonth(int value) => Value = value;

    /// <summary>末日。</summary>
    public static DayOfMonth EndOfMonth => new(EndOfMonthValue);

    /// <summary>保存するときの値(1〜28 か、末日の 31)。</summary>
    public int Value { get; }

    public bool IsEndOfMonth => Value == EndOfMonthValue;

    /// <summary>1〜28 か、末日か(既定の値の 0 は、決まりに合わない)。</summary>
    public bool IsValid => Value is >= 1 and <= LastFixedDay or EndOfMonthValue;

    /// <summary>1〜28日の日。それ以外は失敗(29〜31日は、末日で表す)。</summary>
    public static Result<DayOfMonth> Of(int day) =>
        day is >= 1 and <= LastFixedDay ? new DayOfMonth(day) : MasterDataErrors.InvalidDayOfMonth;

    /// <summary>保存した値から戻す。1〜28 か 31 でなければ、プログラムかデータのまちがい(例外)。</summary>
    public static DayOfMonth FromValue(int value) =>
        value is >= 1 and <= LastFixedDay or EndOfMonthValue
            ? new DayOfMonth(value)
            : throw new ArgumentOutOfRangeException(nameof(value), value, "月の中の日は、1〜28 か、末日(31)です。");

    /// <summary>ある年月の、この日(末日なら、その月の最後の日)。</summary>
    public DateOnly In(int year, int month) =>
        new(year, month, Math.Min(Value, DateTime.DaysInMonth(year, month)));

    public override string ToString() => IsEndOfMonth ? "末日" : $"{Value}日";
}
