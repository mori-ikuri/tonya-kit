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

    /// <summary>
    /// 返品の売上を作る。元の売上(出荷の売上か、赤黒の黒)を指し、返す明細ごとに、マイナスの数量と金額の行を立てる。
    /// 売上の日は、返品の日。得意先・受注・商品・単価・税率の区分は、元の売上から写す。
    /// 金額は、返す数 × 元の単価を、端数処理(<paramref name="roundingMode"/>)で丸めて、マイナスにしたもの。
    /// 返せる数は、元の明細の数から、これまでに返した数を引いた数まで。赤黒で取り消した売上からは、返品できない。
    /// </summary>
    /// <param name="original">返す元の売上。</param>
    /// <param name="relatedSales">元の売上を指している売上(これまでの返品・赤・黒)。</param>
    /// <param name="lines">返す明細と数(バラ)。数が0の明細は、呼ぶ側で除いて渡す。</param>
    /// <param name="returnedOn">返品の日(日本時間の日付)。</param>
    /// <param name="id">返品の売上の Id。</param>
    /// <param name="number">返品の売上の番号(SA)。</param>
    /// <param name="roundingMode">端数処理(会社の設定)。</param>
    public static Result<Sale> CreateReturn(
        Sale original,
        IReadOnlyCollection<Sale> relatedSales,
        IReadOnlyList<SaleReturnLineInput> lines,
        DateOnly returnedOn,
        Guid id,
        string number,
        RoundingMode roundingMode)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(relatedSales);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        EnsureRelatedTo(original, relatedSales);

        if (original.Kind is not (SaleKind.Shipment or SaleKind.Correction))
        {
            return SalesErrors.NotReturnable;
        }

        if (relatedSales.Any(sale => sale.Kind == SaleKind.Reversal))
        {
            return SalesErrors.ReturnAfterReversal;
        }

        if (returnedOn < original.SalesDate)
        {
            return SalesErrors.ReturnDateBeforeSalesDate;
        }

        if (lines.Count == 0)
        {
            return SalesErrors.NoReturnLines;
        }

        if (lines.Select(line => line.OriginalLineId).Distinct().Count() != lines.Count)
        {
            throw new ArgumentException("同じ明細を、2回渡しています。", nameof(lines));
        }

        var quantities = lines.ToDictionary(line => line.OriginalLineId, line => line.Quantity);

        var sale = new Sale(
            id, number, SaleKind.Return, null, original.Id, original.SalesOrderId, original.CustomerId, returnedOn);
        var returnedLines = relatedSales
            .Where(related => related.Kind == SaleKind.Return)
            .SelectMany(related => related.Lines)
            .ToList();
        foreach (var originalLine in original.Lines.OrderBy(line => line.LineNumber))
        {
            if (!quantities.TryGetValue(originalLine.Id, out var quantity))
            {
                continue;
            }

            if (quantity < 1)
            {
                return SalesErrors.InvalidQuantity;
            }

            // 返品の明細の数量は、マイナスで持つ
            var returned = -returnedLines.Where(line => line.OriginalLineId == originalLine.Id).Sum(line => line.Quantity);
            if (quantity > originalLine.Quantity - returned)
            {
                return SalesErrors.ReturnQuantityTooLarge;
            }

            var amount = YenRounding.Round(quantity * originalLine.UnitPrice, roundingMode);
            sale._lines.Add(new SaleLine(
                Guid.CreateVersion7(),
                sale._lines.Count + 1,
                originalLine.ProductId,
                -quantity,
                originalLine.UnitPrice,
                -amount,
                originalLine.TaxCategory,
                originalLine.Id));
        }

        // 元の売上に無い明細を指していた(古い画面など)
        if (sale._lines.Count != lines.Count)
        {
            return SalesErrors.LineNotInOriginalSale;
        }

        return sale;
    }

    /// <summary>
    /// 返品を立てられるかを確かめる(<see cref="CreateReturn"/> と同じ決まり)。伝票の番号を採る前に確かめるために使う。
    /// </summary>
    public static Result ValidateReturn(
        Sale original,
        IReadOnlyCollection<Sale> relatedSales,
        IReadOnlyList<SaleReturnLineInput> lines,
        DateOnly returnedOn)
    {
        var created = CreateReturn(original, relatedSales, lines, returnedOn, Guid.Empty, "(番号を採る前)", RoundingMode.Floor);
        return created.IsSuccess ? Result.Success() : created.Error;
    }

    /// <summary>
    /// 赤黒で直す。元の売上(出荷の売上か、前に直した黒)を、赤(取り消しの伝票)と黒(正しい伝票)の2つの売上で直す。
    /// ・赤:元の明細を、全部マイナスにしたもの。金額は、元の明細の金額をそのままマイナスにする(元の売上と、ちょうど打ち消し合う)。
    /// ・黒:数量は元のまま、単価を直したもの。金額は、数量 × 直した単価を、端数処理(<paramref name="roundingMode"/>)で丸める。
    /// 赤と黒の日付は、どちらも元の売上の日(取引の年月日は変わらない)。得意先・受注・商品・税率の区分は、元の売上から写す。
    /// 1つの売上は、1回だけ赤黒で直せる(もう一度直すときは、黒を直す)。返品のある売上は、赤黒で直せない。
    /// </summary>
    /// <param name="original">直す元の売上。</param>
    /// <param name="relatedSales">元の売上を指している売上(これまでの返品・赤・黒)。</param>
    /// <param name="unitPrices">直した単価(元の明細ごと)。渡さなかった明細は、元の単価のまま。</param>
    /// <param name="reversal">赤の Id と番号。</param>
    /// <param name="correction">黒の Id と番号。</param>
    /// <param name="roundingMode">端数処理(会社の設定)。</param>
    public static Result<SaleReversal> Reverse(
        Sale original,
        IReadOnlyCollection<Sale> relatedSales,
        IReadOnlyList<SaleCorrectionLineInput> unitPrices,
        (Guid Id, string Number) reversal,
        (Guid Id, string Number) correction,
        RoundingMode roundingMode)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(relatedSales);
        ArgumentNullException.ThrowIfNull(unitPrices);
        ArgumentException.ThrowIfNullOrWhiteSpace(reversal.Number);
        ArgumentException.ThrowIfNullOrWhiteSpace(correction.Number);
        EnsureRelatedTo(original, relatedSales);

        if (original.Kind is not (SaleKind.Shipment or SaleKind.Correction))
        {
            return SalesErrors.NotCorrectable;
        }

        if (relatedSales.Any(sale => sale.Kind == SaleKind.Reversal))
        {
            return SalesErrors.AlreadyReversed;
        }

        if (relatedSales.Any(sale => sale.Kind == SaleKind.Return))
        {
            return SalesErrors.CorrectionAfterReturn;
        }

        if (unitPrices.Select(line => line.OriginalLineId).Distinct().Count() != unitPrices.Count)
        {
            throw new ArgumentException("同じ明細を、2回渡しています。", nameof(unitPrices));
        }

        if (unitPrices.Any(input => original.Lines.All(line => line.Id != input.OriginalLineId)))
        {
            return SalesErrors.LineNotInOriginalSale;
        }

        if (unitPrices.Any(input => !UnitPriceRule.IsValid(input.UnitPrice)))
        {
            return SalesErrors.InvalidUnitPrice;
        }

        var newPrices = unitPrices.ToDictionary(line => line.OriginalLineId, line => line.UnitPrice);
        if (original.Lines.All(line => newPrices.GetValueOrDefault(line.Id, line.UnitPrice) == line.UnitPrice))
        {
            return SalesErrors.NothingToCorrect;
        }

        var red = new Sale(
            reversal.Id,
            reversal.Number,
            SaleKind.Reversal,
            null,
            original.Id,
            original.SalesOrderId,
            original.CustomerId,
            original.SalesDate);
        var black = new Sale(
            correction.Id,
            correction.Number,
            SaleKind.Correction,
            null,
            original.Id,
            original.SalesOrderId,
            original.CustomerId,
            original.SalesDate);
        foreach (var line in original.Lines.OrderBy(line => line.LineNumber))
        {
            red._lines.Add(new SaleLine(
                Guid.CreateVersion7(),
                line.LineNumber,
                line.ProductId,
                -line.Quantity,
                line.UnitPrice,
                -line.Amount,
                line.TaxCategory,
                line.Id));

            var unitPrice = newPrices.GetValueOrDefault(line.Id, line.UnitPrice);
            black._lines.Add(new SaleLine(
                Guid.CreateVersion7(),
                line.LineNumber,
                line.ProductId,
                line.Quantity,
                unitPrice,
                YenRounding.Round(line.Quantity * unitPrice, roundingMode),
                line.TaxCategory,
                line.Id));
        }

        return new SaleReversal(red, black);
    }

    /// <summary>
    /// 赤黒で直せるかを確かめる(<see cref="Reverse"/> と同じ決まり)。伝票の番号を採る前に確かめるために使う。
    /// </summary>
    public static Result ValidateReversal(
        Sale original, IReadOnlyCollection<Sale> relatedSales, IReadOnlyList<SaleCorrectionLineInput> unitPrices)
    {
        var reversed = Reverse(
            original,
            relatedSales,
            unitPrices,
            (Guid.Empty, "(番号を採る前)"),
            (Guid.Empty, "(番号を採る前)"),
            RoundingMode.Floor);
        return reversed.IsSuccess ? Result.Success() : reversed.Error;
    }

    /// <summary>渡した「元の売上を指している売上」が、本当に元の売上を指しているかを確かめる(呼ぶ側のまちがいを止める)。</summary>
    private static void EnsureRelatedTo(Sale original, IReadOnlyCollection<Sale> relatedSales)
    {
        if (relatedSales.Any(sale => sale.OriginalSaleId != original.Id))
        {
            throw new ArgumentException("元の売上を指していない売上が、まざっています。", nameof(relatedSales));
        }
    }
}

/// <summary>返品の明細の入力。元の売上の明細と、返す数(バラ。1以上)。</summary>
public readonly record struct SaleReturnLineInput(Guid OriginalLineId, int Quantity);

/// <summary>赤黒の明細の入力。元の売上の明細と、直した単価(税抜。0以上で、小数は2桁まで)。</summary>
public readonly record struct SaleCorrectionLineInput(Guid OriginalLineId, decimal UnitPrice);

/// <summary>赤黒で直した結果。赤(取り消しの伝票)と黒(正しい伝票)。</summary>
public sealed record SaleReversal(Sale Reversal, Sale Correction);
