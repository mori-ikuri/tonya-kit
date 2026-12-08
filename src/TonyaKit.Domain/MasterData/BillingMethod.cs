namespace TonyaKit.Domain.MasterData;

/// <summary>請求の形。得意先ごとに持つ。</summary>
public enum BillingMethod
{
    /// <summary>締め請求:締日ごとに、期間の売上をまとめて請求書1枚にする。</summary>
    Closing = 1,

    /// <summary>都度請求:売上1件ごとに、請求書1枚にする。</summary>
    PerSale = 2,
}
