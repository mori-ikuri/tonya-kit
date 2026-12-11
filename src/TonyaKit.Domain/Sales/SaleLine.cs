using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Sales;

/// <summary>売上の明細。商品と数量と金額と税率の区分の1行。</summary>
public sealed class SaleLine
{
    // 保存の仕組みが読み出すときに使う
    private SaleLine()
    {
    }

    internal SaleLine(
        Guid id,
        int lineNumber,
        Guid productId,
        int quantity,
        decimal unitPrice,
        decimal amount,
        TaxCategory taxCategory,
        Guid? originalLineId)
    {
        Id = id;
        LineNumber = lineNumber;
        ProductId = productId;
        Quantity = quantity;
        UnitPrice = unitPrice;
        Amount = amount;
        TaxCategory = taxCategory;
        OriginalLineId = originalLineId;
    }

    public Guid Id { get; private set; }

    /// <summary>明細の行の番号。1から始まる。</summary>
    public int LineNumber { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>数量(バラ)。出荷と黒は、出した数。返品と赤は、マイナスの数。</summary>
    public int Quantity { get; private set; }

    /// <summary>単価。バラ1つの税抜の値段(受注の単価)。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>金額(税抜)。数量 × 単価を、会社の設定の端数処理で、円に丸めたもの。返品と赤は、マイナスの金額。</summary>
    public decimal Amount { get; private set; }

    /// <summary>
    /// 税率の区分(標準・軽減)。売上を立てたときの、商品の区分を写したもの(あとで商品の区分が変わっても、この明細は変わらない)。
    /// 消費税額は、売上では計算しない(請求書で、税率の区分ごとにまとめて計算する)。
    /// </summary>
    public TaxCategory TaxCategory { get; private set; }

    /// <summary>元の売上の明細(返品・赤・黒の明細だけが持つ)。</summary>
    public Guid? OriginalLineId { get; private set; }
}
