namespace TonyaKit.Application.Sales;

/// <summary>伝票の種類。種類ごとに、連番を別に持つ。</summary>
public enum DocumentKind
{
    /// <summary>受注。</summary>
    SalesOrder = 1,

    /// <summary>出荷。</summary>
    Shipment = 2,

    /// <summary>売上。</summary>
    Sale = 3,

    /// <summary>入金。</summary>
    CustomerPayment = 4,
}

/// <summary>伝票の連番を採る口。実装は、DBのシーケンスを使う。</summary>
public interface IDocumentNumberSequence
{
    /// <summary>その種類の、次の連番を採る。同じ番号は二度と返らない。</summary>
    Task<long> NextAsync(DocumentKind kind, CancellationToken cancellationToken = default);
}
