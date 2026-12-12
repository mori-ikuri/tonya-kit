using System.Globalization;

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

    [Fact(DisplayName = "日付の始まり(日本時間の0時ちょうど)は、UTC では前の日の15時。UTC の時刻で返す")]
    public void StartOf_IsJapanMidnightInUtc()
    {
        var start = JapanCalendar.StartOf(new DateOnly(2027, 1, 4));

        Assert.Equal(new DateTimeOffset(2027, 1, 3, 15, 0, 0, TimeSpan.Zero), start);
        Assert.Equal(TimeSpan.Zero, start.Offset);
    }

    [Theory(DisplayName = "日付の始まりの時刻は、その日付になり、その1マイクロ秒前は、前の日になる(月・年・うるう年の境目も)")]
    [InlineData("2027-01-04")]
    [InlineData("2027-03-01")]
    [InlineData("2028-02-29")]
    [InlineData("2028-01-01")]
    [InlineData("0001-01-02")]
    [InlineData("9999-12-31")]
    public void StartOf_IsTheFirstInstantOfTheDate(string text)
    {
        var date = DateOnly.Parse(text, CultureInfo.InvariantCulture);

        var start = JapanCalendar.StartOf(date);

        Assert.Equal(date, JapanCalendar.DateOf(start));
        Assert.Equal(date.AddDays(-1), JapanCalendar.DateOf(start.AddTicks(-10)));
    }

    [Fact(DisplayName = "0001年1月1日の始まりは、UTC では表せないので、例外になる(探す側は、この日の始まりを比べずに済ませる)")]
    public void StartOf_FirstDate_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => JapanCalendar.StartOf(DateOnly.MinValue));
    }
}
