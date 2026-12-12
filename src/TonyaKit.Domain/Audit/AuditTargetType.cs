namespace TonyaKit.Domain.Audit;

/// <summary>監査の記録の対象の種類(何に)。記録する場面を足すときに、ここも足す。</summary>
public enum AuditTargetType
{
    /// <summary>会社の設定。</summary>
    CompanySettings = 1,

    /// <summary>受注。</summary>
    SalesOrder = 2,

    /// <summary>出荷。</summary>
    Shipment = 3,

    /// <summary>保存した書類。</summary>
    StoredDocument = 4,

    /// <summary>売上。</summary>
    Sale = 5,

    /// <summary>請求書。</summary>
    Invoice = 6,

    /// <summary>入金(消込の行を含む)。</summary>
    CustomerPayment = 7,

    /// <summary>注文書の取り込み(下書きと、直した所を含む)。</summary>
    OrderDocumentIntake = 8,

    /// <summary>呼び名の表の1行(得意先の書き方 → 自社の商品)。</summary>
    CustomerProductAlias = 9,
}
