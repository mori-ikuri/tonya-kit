using System.Globalization;

namespace TonyaKit.Domain.Tests;

/// <summary>端数処理(切り捨て・四捨五入・切り上げ)。円未満を丸める。</summary>
public class YenRoundingTests
{
    [Theory(DisplayName = "端数処理の3つの形で、円未満を丸める")]
    [InlineData("26.64", RoundingMode.Floor, "26")]
    [InlineData("26.64", RoundingMode.HalfUp, "27")]
    [InlineData("26.64", RoundingMode.Ceiling, "27")]
    [InlineData("26.5", RoundingMode.Floor, "26")]
    [InlineData("26.5", RoundingMode.HalfUp, "27")]
    [InlineData("26.5", RoundingMode.Ceiling, "27")]
    [InlineData("26.49", RoundingMode.Floor, "26")]
    [InlineData("26.49", RoundingMode.HalfUp, "26")]
    [InlineData("26.49", RoundingMode.Ceiling, "27")]
    [InlineData("26.01", RoundingMode.Ceiling, "27")]
    public void Rounds_with_each_mode(string amount, RoundingMode mode, string expected)
    {
        Assert.Equal(Parse(expected), YenRounding.Round(Parse(amount), mode));
    }

    [Theory(DisplayName = "円の整数は、どの形でも、そのまま")]
    [InlineData(RoundingMode.Floor)]
    [InlineData(RoundingMode.HalfUp)]
    [InlineData(RoundingMode.Ceiling)]
    public void Whole_yen_stays_the_same(RoundingMode mode)
    {
        Assert.Equal(80m, YenRounding.Round(80m, mode));
        Assert.Equal(0m, YenRounding.Round(0m, mode));
        Assert.Equal(-80m, YenRounding.Round(-80m, mode));
    }

    [Theory(DisplayName = "負の金額は、絶対値を丸めてから符号を戻す(赤伝が黒伝と打ち消し合う)")]
    [InlineData("-26.64", RoundingMode.Floor, "-26")]
    [InlineData("-26.64", RoundingMode.HalfUp, "-27")]
    [InlineData("-26.64", RoundingMode.Ceiling, "-27")]
    [InlineData("-26.5", RoundingMode.HalfUp, "-27")]
    [InlineData("-26.49", RoundingMode.HalfUp, "-26")]
    public void Negative_amounts_round_symmetrically(string amount, RoundingMode mode, string expected)
    {
        var negative = Parse(amount);

        Assert.Equal(Parse(expected), YenRounding.Round(negative, mode));
        Assert.Equal(-YenRounding.Round(-negative, mode), YenRounding.Round(negative, mode));
    }

    [Fact(DisplayName = "0に丸まった負の金額は、符号のない0になる")]
    public void Negative_amount_rounded_to_zero_has_no_sign()
    {
        var rounded = YenRounding.Round(-0.4m, RoundingMode.Floor);

        Assert.Equal(0m, rounded);
        Assert.Equal("0", rounded.ToString(CultureInfo.InvariantCulture));
    }

    [Fact(DisplayName = "知らない端数処理は、思いがけない失敗(例外)")]
    public void Unknown_mode_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => YenRounding.Round(1.5m, (RoundingMode)99));
    }

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
