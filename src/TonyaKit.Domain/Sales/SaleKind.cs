namespace TonyaKit.Domain.Sales;

/// <summary>
/// 売上の種類。売上は足すだけで、直すときは、新しい売上を足す。
/// 出荷で立つ売上のほかに、返品(マイナスの売上)と、赤黒の赤(取り消しの伝票)・黒(正しい伝票)がある。
/// </summary>
public enum SaleKind
{
    /// <summary>出荷。出荷の確定で立つ売上。</summary>
    Shipment = 1,

    /// <summary>返品。元の売上を指す、マイナスの売上。返品の日に立ち、在庫が戻る。</summary>
    Return = 2,

    /// <summary>赤(取り消しの伝票)。元の売上を、全部マイナスにして打ち消す。日付は、元の売上の日。</summary>
    Reversal = 3,

    /// <summary>黒(正しい伝票)。赤で打ち消した売上の、正しい中身。日付は、元の売上の日。</summary>
    Correction = 4,
}
