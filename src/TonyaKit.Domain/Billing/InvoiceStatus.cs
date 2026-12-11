namespace TonyaKit.Domain.Billing;

/// <summary>請求書の状態。発行した請求書は書き換えない。直すときは、取り消して出し直す(どちらも残す)。</summary>
public enum InvoiceStatus
{
    /// <summary>発行済み。</summary>
    Issued = 1,

    /// <summary>取消。取り消した請求書も、番号と中身を残す。</summary>
    Cancelled = 2,
}
