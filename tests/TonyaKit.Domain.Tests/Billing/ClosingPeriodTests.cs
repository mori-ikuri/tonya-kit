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
}
