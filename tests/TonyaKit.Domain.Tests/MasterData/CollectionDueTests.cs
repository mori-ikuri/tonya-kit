using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>回収の期日の日付(もとの日の月から、何か月あとの何日)。</summary>
public class CollectionDueTests
{
    [Theory(DisplayName = "もとの日の月から数えて、何か月あとの何日(末日は、その月の日数で止める。年もまたぐ)")]
    [InlineData(1, 31, "2027-01-20", "2027-02-28")]
    [InlineData(0, 31, "2027-01-20", "2027-01-31")]
    [InlineData(1, 10, "2026-12-20", "2027-01-10")]
    [InlineData(2, 10, "2027-01-31", "2027-03-10")]
    [InlineData(1, 31, "2028-01-31", "2028-02-29")]
    [InlineData(12, 31, "2027-01-04", "2028-01-31")]
    public void Due_date_counts_months_from_the_base_date(int monthsAfter, int day, string baseDate, string expected)
    {
        var dayOfMonth = day == DayOfMonth.EndOfMonthValue ? DayOfMonth.EndOfMonth : DayOfMonth.Of(day).Value;

        var due = new CollectionDue(monthsAfter, dayOfMonth).DueDateFrom(DateOnly.Parse(baseDate));

        Assert.Equal(DateOnly.Parse(expected), due);
    }
}
