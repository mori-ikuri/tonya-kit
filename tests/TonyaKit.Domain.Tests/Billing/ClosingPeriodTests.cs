using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.Billing;

/// <summary>締めの期間(締めの日と、前の月の締めの日の次の日)。</summary>
public class ClosingPeriodTests
{
    private static readonly DayOfMonth Twentieth = DayOfMonth.Of(20).Value;

    [Theory(DisplayName = "期間は、前の月の締めの日の次の日から、締めの日まで(年をまたぐ・2月の末日も)")]
    [InlineData(20, "2027-01-20", "2026-12-21")]
    [InlineData(20, "2027-03-20", "2027-02-21")]
    [InlineData(31, "2027-01-31", "2027-01-01")]
    [InlineData(31, "2027-02-28", "2027-02-01")]
    [InlineData(31, "2027-03-31", "2027-03-01")]
    [InlineData(31, "2028-02-29", "2028-02-01")]
    public void Period_starts_the_day_after_the_previous_closing(int day, string closing, string expectedStart)
    {
        var closingDay = day == DayOfMonth.EndOfMonthValue ? DayOfMonth.EndOfMonth : DayOfMonth.Of(day).Value;

        var period = ClosingPeriod.Of(closingDay, DateOnly.Parse(closing)).Value;

        Assert.Equal(DateOnly.Parse(expectedStart), period.Start);
        Assert.Equal(DateOnly.Parse(closing), period.ClosingDate);
    }

    [Theory(DisplayName = "締めの日が、締日に合わなければ失敗")]
    [InlineData(20, "2027-01-19")]
    [InlineData(20, "2027-01-31")]
    [InlineData(31, "2027-02-27")]
    [InlineData(31, "2027-01-30")]
    public void Closing_date_must_match_the_closing_day(int day, string closing)
    {
        var closingDay = day == DayOfMonth.EndOfMonthValue ? DayOfMonth.EndOfMonth : DayOfMonth.Of(day).Value;

        Assert.Equal(BillingErrors.InvalidClosingDate, ClosingPeriod.Of(closingDay, DateOnly.Parse(closing)).Error);
    }

    [Theory(DisplayName = "その日までに来た、いちばん新しい締めの日(締めの日の当日を含む)")]
    [InlineData("2027-01-19", "2026-12-20")]
    [InlineData("2027-01-20", "2027-01-20")]
    [InlineData("2027-01-21", "2027-01-20")]
    [InlineData("2027-01-05", "2026-12-20")]
    public void Latest_closing_up_to_a_day(string today, string expectedClosing)
    {
        Assert.Equal(DateOnly.Parse(expectedClosing), ClosingPeriod.LatestUpTo(Twentieth, DateOnly.Parse(today)).ClosingDate);
    }

    [Fact(DisplayName = "末日締めは、月末の当日から、その月の締めになる")]
    public void End_of_month_closing_is_reached_on_the_last_day()
    {
        Assert.Equal(new DateOnly(2026, 12, 31), ClosingPeriod.LatestUpTo(DayOfMonth.EndOfMonth, new DateOnly(2027, 1, 30)).ClosingDate);
        Assert.Equal(new DateOnly(2027, 1, 31), ClosingPeriod.LatestUpTo(DayOfMonth.EndOfMonth, new DateOnly(2027, 1, 31)).ClosingDate);
        Assert.Equal(new DateOnly(2027, 1, 31), ClosingPeriod.LatestUpTo(DayOfMonth.EndOfMonth, new DateOnly(2027, 2, 1)).ClosingDate);
    }

    [Theory(DisplayName = "次の締めの日は、その日より後に来る、いちばん近い締めの日(締めの日の当日は、次の月。年をまたぐ・月末・うるう年も)")]
    [InlineData(20, "2027-01-19", "2027-01-20")]
    [InlineData(20, "2027-01-20", "2027-02-20")]
    [InlineData(20, "2027-01-21", "2027-02-20")]
    [InlineData(20, "2026-12-25", "2027-01-20")]
    [InlineData(1, "2027-01-01", "2027-02-01")]
    [InlineData(28, "2027-02-27", "2027-02-28")]
    [InlineData(31, "2027-01-30", "2027-01-31")]
    [InlineData(31, "2027-01-31", "2027-02-28")]
    [InlineData(31, "2027-02-28", "2027-03-31")]
    [InlineData(31, "2026-12-31", "2027-01-31")]
    [InlineData(31, "2028-01-31", "2028-02-29")]
    [InlineData(31, "2028-02-28", "2028-02-29")]
    public void Next_closing_date_after_a_day(int day, string today, string expected)
    {
        var closingDay = day == DayOfMonth.EndOfMonthValue ? DayOfMonth.EndOfMonth : DayOfMonth.Of(day).Value;

        Assert.Equal(DateOnly.Parse(expected), ClosingPeriod.NextClosingDateAfter(closingDay, DateOnly.Parse(today)));
    }

    [Fact(DisplayName = "次の締めの日は、その日までに来た締めの日の、次の締めの日(間に、ほかの締めの日が無い。2年の毎日)")]
    public void Next_closing_date_follows_the_latest_closing()
    {
        DayOfMonth[] closingDays = [DayOfMonth.Of(1).Value, DayOfMonth.Of(15).Value, Twentieth, DayOfMonth.Of(28).Value, DayOfMonth.EndOfMonth];
        foreach (var closingDay in closingDays)
        {
            for (var today = new DateOnly(2027, 1, 1); today <= new DateOnly(2028, 12, 31); today = today.AddDays(1))
            {
                var next = ClosingPeriod.NextClosingDateAfter(closingDay, today);

                // 次の締めの日は、締日に合う、その日より後の日。その前の日までに来た締めの日は、その日までに来た締めの日と同じ
                Assert.True(next > today, $"{closingDay} {today}");
                Assert.True(ClosingPeriod.Of(closingDay, next).IsSuccess, $"{closingDay} {today}");
                Assert.Equal(
                    ClosingPeriod.LatestUpTo(closingDay, today).ClosingDate,
                    ClosingPeriod.LatestUpTo(closingDay, next.AddDays(-1)).ClosingDate);
            }
        }
    }

    [Fact(DisplayName = "締日が決まりに合わなければ(既定の値)、次の締めの日は出さない(プログラムのまちがい)")]
    public void Next_closing_date_needs_a_valid_closing_day()
    {
        Assert.Throws<ArgumentException>(() => ClosingPeriod.NextClosingDateAfter(default, new DateOnly(2027, 1, 5)));
    }
}
