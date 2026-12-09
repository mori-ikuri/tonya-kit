using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Billing;

/// <summary>
/// 請求書の行。売上の明細1行を、発行した時の中身で写したもの(あとで商品の名前などが変わっても、この行は変わらない)。
/// 返品と赤はマイナスの金額。返品・赤・黒の行は、元の売上の日と番号も持つ。
/// </summary>
public sealed class InvoiceLine
{
    // 保存の仕組みが読み出すときに使う
    private InvoiceLine()
    {
        SaleNumber = null!;
        ProductCode = null!;
        ProductName = null!;
    }

    internal InvoiceLine(
        Guid id,
        int lineNumber,
        InvoiceLineSale sale,
        InvoiceProduct product,
        int quantity,
        decimal unitPrice,
        decimal amount,
        TaxCategory taxCategory,
        decimal taxPercent)
    {
        Id = id;
        LineNumber = lineNumber;
        SaleId = sale.SaleId;
        SaleNumber = sale.SaleNumber;
        SaleKind = sale.SaleKind;
        SalesDate = sale.SalesDate;
        OriginalSaleNumber = sale.OriginalSaleNumber;
        OriginalSalesDate = sale.OriginalSalesDate;
        ProductCode = product.Code;
        ProductName = product.Name;
        Quantity = quantity;
        UnitPrice = unitPrice;
        Amount = amount;
        TaxCategory = taxCategory;
        TaxPercent = taxPercent;
    }

    public Guid Id { get; private set; }

    /// <summary>行の番号。1から始まる。</summary>
    public int LineNumber { get; private set; }

    public Guid SaleId { get; private set; }

    public string SaleNumber { get; private set; }

    /// <summary>売上の種類(出荷・返品・赤・黒)。</summary>
    public SaleKind SaleKind { get; private set; }

    /// <summary>取引の年月日(売上の日)。返品は返品の日、赤と黒は元の売上の日。</summary>
    public DateOnly SalesDate { get; private set; }

    /// <summary>元の売上の番号(返品・赤・黒だけ)。</summary>
    public string? OriginalSaleNumber { get; private set; }

    /// <summary>元の売上の日(返品・赤・黒だけ)。返品の行では、元の取引の年月日として載せる。</summary>
    public DateOnly? OriginalSalesDate { get; private set; }

    public string ProductCode { get; private set; }

    public string ProductName { get; private set; }

    /// <summary>数量(バラ)。返品と赤はマイナス。</summary>
    public int Quantity { get; private set; }

    public decimal UnitPrice { get; private set; }

    /// <summary>金額(税抜)。返品と赤はマイナス。</summary>
    public decimal Amount { get; private set; }

    public TaxCategory TaxCategory { get; private set; }

    /// <summary>税率(百分率。10% なら 10)。行の売上の日(返品は元の売上の日)に使う税率。</summary>
    public decimal TaxPercent { get; private set; }

    /// <summary>軽減税率の対象か(請求書で、印を付ける)。</summary>
    public bool IsReducedRate => TaxCategory == TaxCategory.Reduced;
}
