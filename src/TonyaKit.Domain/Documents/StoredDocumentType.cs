namespace TonyaKit.Domain.Documents;

/// <summary>書類の種類(電子取引データとして保存するもの)。</summary>
public enum StoredDocumentType
{
    /// <summary>注文書(得意先から受け取ったもの)。</summary>
    OrderDocument = 1,

    /// <summary>請求書(自社がデータで渡したものの写し)。</summary>
    Invoice = 2,

    /// <summary>納品書(自社がデータで渡したものの写し)。</summary>
    DeliveryNote = 3,

    /// <summary>仕入先の請求書(仕入先から受け取ったもの)。</summary>
    SupplierInvoice = 4,
}
