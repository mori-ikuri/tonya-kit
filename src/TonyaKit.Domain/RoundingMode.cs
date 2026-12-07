namespace TonyaKit.Domain;

/// <summary>
/// 端数処理。円未満の丸め方。会社の設定で選ぶ(既定は切り捨て)。
/// 負の金額(返品・赤伝)は、絶対値を丸めてから符号を戻す(<see cref="YenRounding"/>)。
/// </summary>
public enum RoundingMode
{
    /// <summary>切り捨て。</summary>
    Floor = 1,

    /// <summary>四捨五入。</summary>
    HalfUp = 2,

    /// <summary>切り上げ。</summary>
    Ceiling = 3,
}
