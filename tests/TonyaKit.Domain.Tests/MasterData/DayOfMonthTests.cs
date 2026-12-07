using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>月の中の日(締日・回収の日)。1〜28日か、末日。</summary>
public class DayOfMonthTests
{
    [Theory(DisplayName = "1〜28日は、日で決められる")]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(28)]
    public void Days_one_to_twenty_eight_are_accepted(int day)
    {
        var result = DayOfMonth.Of(day);

        Assert.True(result.IsSuccess);
        Assert.Equal(day, result.Value.Value);
        Assert.False(result.Value.IsEndOfMonth);
        Assert.Equal($"{day}日", result.Value.ToString());
    }

    [Theory(DisplayName = "29〜31日と、0以下は、日では決められない(29〜31日は末日で表す)")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(29)]
    [InlineData(30)]
    [InlineData(31)]
    public void Other_days_are_rejected(int day)
    {
        Assert.Equal(MasterDataErrors.InvalidDayOfMonth, DayOfMonth.Of(day).Error);
    }

    [Theory(DisplayName = "その月の日にすると、末日は、その月の最後の日になる")]
    [InlineData(2027, 1, "2027-01-31")]
    [InlineData(2027, 2, "2027-02-28")]
    [InlineData(2028, 2, "2028-02-29")]
    [InlineData(2027, 4, "2027-04-30")]
    public void End_of_month_is_the_last_day_of_each_month(int year, int month, string expected)
    {
        var day = DayOfMonth.EndOfMonth;

        Assert.True(day.IsEndOfMonth);
        Assert.Equal("末日", day.ToString());
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), day.In(year, month));
    }

    [Fact(DisplayName = "日で決めた日は、どの月でもその日になる")]
    public void Fixed_day_is_the_same_in_every_month()
    {
        var twentieth = DayOfMonth.Of(20).Value;

        Assert.Equal(new DateOnly(2027, 2, 20), twentieth.In(2027, 2));
        Assert.Equal(new DateOnly(2027, 12, 20), twentieth.In(2027, 12));
    }

    [Theory(DisplayName = "保存した値(1〜28 か 31)から戻せる。それ以外は、データのまちがい(例外)")]
    [InlineData(1, true)]
    [InlineData(28, true)]
    [InlineData(31, true)]
    [InlineData(0, false)]
    [InlineData(29, false)]
    [InlineData(30, false)]
    public void Restores_from_the_stored_value(int value, bool valid)
    {
        if (valid)
        {
            var day = DayOfMonth.FromValue(value);
            Assert.Equal(value, day.Value);
            Assert.True(day.IsValid);
            Assert.Equal(value == 31, day.IsEndOfMonth);
        }
        else
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => DayOfMonth.FromValue(value));
        }
    }

    [Fact(DisplayName = "既定の値(0)は、決まりに合わない")]
    public void Default_is_not_valid()
    {
        Assert.False(default(DayOfMonth).IsValid);
    }
}
