namespace TonyaKit.Domain.Tests;

/// <summary>業務の日付は、日本時間で数える。</summary>
public class JapanCalendarTests
{
    [Fact(DisplayName = "UTCの15時は、日本では次の日の0時になる")]
    public void DateOf_AtJapanMidnight_IsNextDay()
    {
        var instant = new DateTimeOffset(2027, 1, 3, 15, 0, 0, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2027, 1, 4), JapanCalendar.DateOf(instant));
    }

    [Fact(DisplayName = "UTCの14時59分は、日本ではまだ同じ日")]
    public void DateOf_JustBeforeJapanMidnight_IsSameDay()
    {
        var instant = new DateTimeOffset(2027, 1, 3, 14, 59, 59, TimeSpan.Zero);

        Assert.Equal(new DateOnly(2027, 1, 3), JapanCalendar.DateOf(instant));
    }

    [Fact(DisplayName = "ほかの時差で渡された時刻も、日本時間の日付に直す")]
    public void DateOf_WithOtherOffset_UsesJapanDate()
    {
        // ニューヨークの1月3日 12時(UTC-5)は、日本では1月4日 2時
        var instant = new DateTimeOffset(2027, 1, 3, 12, 0, 0, TimeSpan.FromHours(-5));

        Assert.Equal(new DateOnly(2027, 1, 4), JapanCalendar.DateOf(instant));
    }
}
