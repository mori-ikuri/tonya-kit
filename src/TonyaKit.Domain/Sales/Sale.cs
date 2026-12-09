using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Sales;

/// <summary>
/// 売上。売った記録。足すだけで、書き換えない(直すときは、返品か赤黒で、新しい売上を足す)。
/// 種類(<see cref="SaleKind"/>)ごとの立ち方:
/// ・出荷:出荷を確定したときに、出荷1回につき1件。売上の日は、出荷した日。
///   明細は、出荷の明細から作る(商品と数量は出荷の明細、単価は受注の明細、税率の区分は売上を立てるときの商品の区分)。
/// ・返品・赤・黒:元の売上を指して立てる(得意先・受注・税率の区分は、元の売上から写す)。
/// 行の金額 = 数量 × 単価を、会社の設定の端数処理で、円に丸める。
/// 消費税は、売上では計算しない(請求書で、税率ごとにまとめて計算する。docs/03)。
/// </summary>
public sealed class Sale
{
    private readonly List<SaleLine> _lines = [];

    // 保存の仕組みが読み出すときに使う
    private Sale()
    {
        Number = null!;
    }

    private Sale(
        Guid id,
        string number,
        SaleKind kind,
        Guid? shipmentId,
        Guid? originalSaleId,
        Guid salesOrderId,
        Guid customerId,
        DateOnly salesDate)
    {
        Id = id;
        Number = number;
        Kind = kind;
        ShipmentId = shipmentId;
        OriginalSaleId = originalSaleId;
        SalesOrderId = salesOrderId;
        CustomerId = customerId;
        SalesDate = salesDate;
    }

    public Guid Id { get; private set; }

    /// <summary>伝票の番号(例:SA-2701-0001)。主キーとは別に持つ。</summary>
    public string Number { get; private set; }

    /// <summary>売上の種類(出荷・返品・赤・黒)。</summary>
    public SaleKind Kind { get; private set; }

    /// <summary>もとの出荷(出荷の売上だけが持つ)。出荷1回につき、売上1件。</summary>
    public Guid? ShipmentId { get; private set; }

    /// <summary>元の売上(返品・赤・黒だけが持つ)。返品なら返した売上、赤黒なら直した売上。</summary>
    public Guid? OriginalSaleId { get; private set; }

    public Guid SalesOrderId { get; private set; }

    /// <summary>得意先(受注の得意先)。請求で、得意先ごとに売上をまとめるときに使う。</summary>
    public Guid CustomerId { get; private set; }

    /// <summary>
    /// 売上の日(日本時間の日付。取引の年月日)。出荷は出荷した日、返品は返品の日、赤と黒は元の売上の日。
    /// </summary>
    public DateOnly SalesDate { get; private set; }

    /// <summary>明細(出荷の明細の順)。</summary>
    public IReadOnlyList<SaleLine> Lines => _lines;

    /// <summary>合計の金額(税抜)。行の金額の合計。</summary>
    public decimal TotalAmount => _lines.Sum(line => line.Amount);

    /// <summary>
    /// 確定した出荷から、売上を作る。売上の日は出荷日、得意先は受注の得意先。
    /// 明細は、出荷の明細ごとに1行。金額は、数量 × 受注の単価を、端数処理(<paramref name="roundingMode"/>)で丸める。
    /// 税率の区分は、渡した、いまの商品の区分(<paramref name="taxCategories"/>。商品ごと)を写す。
    /// </summary>
    public static Result<Sale> CreateFor(
        Shipment shipment,
        SalesOrder order,
        IReadOnlyDictionary<Guid, TaxCategory> taxCategories,
        Guid id,
        string number,
        RoundingMode roundingMode)
    {
        ArgumentNullException.ThrowIfNull(shipment);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(taxCategories);
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (shipment.SalesOrderId != order.Id)
        {
            return SalesErrors.OrderMismatch;
        }

        if (shipment.Status != ShipmentStatus.Shipped || shipment.ShippedOn is not { } shippedOn)
        {
            return SalesErrors.ShipmentNotShipped;
        }

        var sale = new Sale(id, number, SaleKind.Shipment, shipment.Id, null, order.Id, order.CustomerId, shippedOn);
        foreach (var line in shipment.Lines.OrderBy(line => line.LineNumber))
        {
            // 出荷の明細は、かならず受注の明細を指す(指していないのは、呼ぶ側のまちがい)
            var orderLine = order.Lines.SingleOrDefault(orderLine => orderLine.Id == line.SalesOrderLineId)
                ?? throw new InvalidOperationException("出荷の明細が、受注の明細を指していません。");

            // 出す商品の区分は、かならず渡す(渡していないのは、呼ぶ側のまちがい)
            if (!taxCategories.TryGetValue(orderLine.ProductId, out var taxCategory))
            {
                throw new InvalidOperationException("売上の明細の商品の、税率の区分が渡されていません。");
            }

            var amount = YenRounding.Round(line.Quantity * orderLine.UnitPrice, roundingMode);
            sale._lines.Add(new SaleLine(
                Guid.CreateVersion7(),
                line.LineNumber,
                orderLine.ProductId,
                line.Quantity,
                orderLine.UnitPrice,
                amount,
                taxCategory,
                null));
        }

        return sale;
    }
}
