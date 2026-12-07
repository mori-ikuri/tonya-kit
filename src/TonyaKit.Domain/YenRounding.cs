namespace TonyaKit.Domain;

/// <summary>円未満の端数を、端数処理(<see cref="RoundingMode"/>)のとおりに丸める。</summary>
public static class YenRounding
{
    /// <summary>
    /// 円の整数に丸める。
    /// 負の金額は、絶対値を丸めてから符号を戻す(例:切り捨てで -26.64 → -26)。
    /// 赤伝(マイナスの伝票)が、もとの黒伝と、ちょうど打ち消し合うようにするため。
    /// </summary>
    public static decimal Round(decimal amount, RoundingMode mode)
    {
        var magnitude = Math.Abs(amount);
        var rounded = mode switch
        {
            RoundingMode.Floor => decimal.Floor(magnitude),
            RoundingMode.HalfUp => decimal.Round(magnitude, 0, MidpointRounding.AwayFromZero),
            RoundingMode.Ceiling => decimal.Ceiling(magnitude),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "知らない端数処理です。"),
        };

        // 0 に丸まったときは、符号を付けない(-0 にしない)
        return amount < 0m && rounded != 0m ? -rounded : rounded;
    }
}
