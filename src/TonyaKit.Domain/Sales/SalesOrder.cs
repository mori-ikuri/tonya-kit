using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Sales;

/// <summary>
/// 受注。得意先からの注文。得意先・納品先・希望の納期・明細(商品・数量・単価)を持つ。
/// 状態は「下書き → 確定 → 一部出荷 → 出荷済み」。下書きは自由に直せるが、確定したら書き換えられない。
/// 分けて出荷すると、残りがある間は一部出荷になる。確定のあと・出荷の前(確定のまま)なら、取り消せる(確定 → 取消)。
/// </summary>
public sealed class SalesOrder
{
    /// <summary>
    /// 金額の上限(12桁)。明細の金額(数量 × 単価を、端数処理で円に丸めた額)も、その合計(税抜)も。
    /// 保存した書類の金額の上限と同じ値にしておく
    /// (注文書の取り込みの確定で、原本を保存した書類にするときに、書類の決まりで断られないように)。
    /// </summary>
    public const decimal MaxAmount = 999_999_999_999m;

    private readonly List<SalesOrderLine> _lines = [];

    // 保存の仕組みが読み出すときに使う
    private SalesOrder()
    {
        Number = null!;
    }

    private SalesOrder(Guid id, string number, Guid customerId, DateOnly orderDate)
    {
        Id = id;
        Number = number;
        CustomerId = customerId;
        OrderDate = orderDate;
        Status = SalesOrderStatus.Draft;
    }

    public Guid Id { get; private set; }

    /// <summary>伝票の番号(例:SO-2701-0001)。主キーとは別に持つ。</summary>
    public string Number { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>
    /// 納品先(届ける場所)。得意先の納品先から選ぶ。下書きのうちは空でもよいが、確定には要る。
    /// 期1-1までに確定した受注には、無いことがある。
    /// </summary>
    public Guid? ShipToId { get; private set; }

    /// <summary>受注日。日本時間の日付。</summary>
    public DateOnly OrderDate { get; private set; }

    /// <summary>希望の納期。日本時間の日付。無くてもよい。受注日より前にはできない。</summary>
    public DateOnly? RequestedDeliveryDate { get; private set; }

    public SalesOrderStatus Status { get; private set; }

    public IReadOnlyList<SalesOrderLine> Lines => _lines;

    /// <summary>出荷を待っている受注か(確定か一部出荷)。引当と、受注残の引き当て直しの相手になる。</summary>
    public bool IsOpen => Status is SalesOrderStatus.Confirmed or SalesOrderStatus.PartiallyShipped;

    /// <summary>受注残(在庫が足りず、まだ引き当てていない分)があるか。出荷を待っている受注だけが持つ。</summary>
    public bool HasBackorder => IsOpen && _lines.Any(line => line.BackorderQuantity > 0);

    /// <summary>下書きの受注を作る。明細は、あとから入れる。</summary>
    public static Result<SalesOrder> CreateDraft(Guid id, string number, Guid customerId, DateOnly orderDate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);

        if (customerId == Guid.Empty)
        {
            return SalesErrors.CustomerRequired;
        }

        return new SalesOrder(id, number, customerId, orderDate);
    }

    /// <summary>得意先を変える。下書きのときだけできる。</summary>
    public Result ChangeCustomer(Guid customerId)
    {
        if (Status != SalesOrderStatus.Draft)
        {
            return SalesErrors.NotEditable;
        }

        if (customerId == Guid.Empty)
        {
            return SalesErrors.CustomerRequired;
        }

        CustomerId = customerId;
        return Result.Success();
    }

    /// <summary>
    /// 納品先を変える。下書きのときだけできる。null は「まだ選んでいない」。
    /// その得意先の納品先かどうかは、マスタを読む側(Application)が確かめる。
    /// </summary>
    public Result ChangeShipTo(Guid? shipToId)
    {
        if (Status != SalesOrderStatus.Draft)
        {
            return SalesErrors.NotEditable;
        }

        ShipToId = shipToId == Guid.Empty ? null : shipToId;
        return Result.Success();
    }

    /// <summary>希望の納期を変える。下書きのときだけできる。null は「希望なし」。</summary>
    public Result ChangeRequestedDeliveryDate(DateOnly? requestedDeliveryDate)
    {
        if (Status != SalesOrderStatus.Draft)
        {
            return SalesErrors.NotEditable;
        }

        var validated = ValidateRequestedDeliveryDate(OrderDate, requestedDeliveryDate);
        if (validated.IsFailure)
        {
            return validated;
        }

        RequestedDeliveryDate = requestedDeliveryDate;
        return Result.Success();
    }

    /// <summary>
    /// 希望の納期が、受注日より前でないかを確かめる。
    /// 伝票の番号を採る前に確かめられるように、受注を作らなくても呼べる。
    /// </summary>
    public static Result ValidateRequestedDeliveryDate(DateOnly orderDate, DateOnly? requestedDeliveryDate) =>
        requestedDeliveryDate < orderDate ? SalesErrors.RequestedDeliveryDateBeforeOrderDate : Result.Success();

    /// <summary>
    /// 明細を、渡された中身に入れ替える。下書きのときだけできる。
    /// 1行でも決まりに反していれば、何も変えずに失敗を返す。
    /// 金額の上限は、ここでは見ない(端数処理が要るので、保存の前に <see cref="ValidateAmounts"/> で確かめる)。
    /// </summary>
    public Result ReplaceLines(IEnumerable<SalesOrderLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (Status != SalesOrderStatus.Draft)
        {
            return SalesErrors.NotEditable;
        }

        var inputs = lines.ToList();
        var validated = ValidateLines(inputs);
        if (validated.IsFailure)
        {
            return validated;
        }

        _lines.Clear();
        var lineNumber = 0;
        foreach (var input in inputs)
        {
            lineNumber++;

            // 明細の主キーは、外から指定する意味がないので、ここで時刻順のUUID(版7)を振る
            _lines.Add(new SalesOrderLine(
                Guid.CreateVersion7(), lineNumber, input.ProductId, input.Quantity, input.UnitPrice));
        }

        return Result.Success();
    }

    /// <summary>
    /// 明細の中身が決まりに合っているかを確かめる(商品がある・数量は1以上・単価は0以上で小数2桁まで)。
    /// 伝票の番号を採る前に確かめられるように、受注を作らなくても呼べる。
    /// </summary>
    public static Result ValidateLines(IEnumerable<SalesOrderLineInput> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        foreach (var input in lines)
        {
            if (input.ProductId == Guid.Empty)
            {
                return SalesErrors.ProductRequired;
            }

            if (input.Quantity < 1)
            {
                return SalesErrors.InvalidQuantity;
            }

            if (!UnitPriceRule.IsValid(input.UnitPrice))
            {
                return SalesErrors.InvalidUnitPrice;
            }
        }

        return Result.Success();
    }

    /// <summary>
    /// 明細の金額(数量 × 単価を、端数処理で円に丸めた額)と、その合計(税抜)が、上限(<see cref="MaxAmount"/>)を超えないかを確かめる。
    /// 伝票の番号を採る前に確かめられるように、受注を作らなくても呼べる。<see cref="ValidateLines"/> を通った明細を渡す。
    /// 受注は金額を持たない(端数処理は会社の設定で、あとから変わりうる)ので、保存するたびに、そのときの端数処理で確かめる。
    /// 金額の式は、売上の明細の金額と同じ(明細ごとに丸めてから、足す)。
    /// </summary>
    public static Result ValidateAmounts(IEnumerable<SalesOrderLineInput> lines, RoundingMode roundingMode)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var total = 0m;
        foreach (var input in lines)
        {
            // 単価だけで上限を超える明細は、掛ける前に断る(数量は1以上なので、どの端数処理でも、金額が上限を超える)。
            // けた外れの単価に数量を掛けて、decimal があふれる(例外になる)のを防ぐ。
            // 「上限より大きい」で断らないのは、切り捨てで上限ちょうどになる単価(999,999,999,999.99円 × 1)まで断らないため
            if (input.UnitPrice >= MaxAmount + 1m)
            {
                return SalesErrors.AmountTooLarge;
            }

            // 明細の金額。金額は0以上なので、下の合計の比べだけでも同じ受注を断るが、決まりの言葉のとおり、明細ごとにも比べる
            var amount = YenRounding.Round(input.Quantity * input.UnitPrice, roundingMode);
            if (amount > MaxAmount)
            {
                return SalesErrors.AmountTooLarge;
            }

            // 足すたびに比べる(行がいくつあっても、合計が、上限の2倍より大きくならない)
            total += amount;
            if (total > MaxAmount)
            {
                return SalesErrors.AmountTooLarge;
            }
        }

        return Result.Success();
    }

    /// <summary>確定する:下書き → 確定。明細が1行以上と、納品先が要る。</summary>
    public Result Confirm()
    {
        if (Status != SalesOrderStatus.Draft)
        {
            return SalesErrors.AlreadyConfirmed;
        }

        if (_lines.Count == 0)
        {
            return SalesErrors.NoLines;
        }

        if (ShipToId is null)
        {
            return SalesErrors.ShipToRequired;
        }

        Status = SalesOrderStatus.Confirmed;
        return Result.Success();
    }

    /// <summary>
    /// 取り消せるか:確定のあと・出荷の前(確定のまま)だけ。
    /// 下書きは取り消さない(下書きのまま置いておける)。1つでも出荷した受注は、取り消さない(返品で扱う)。
    /// </summary>
    public Result CanCancel() =>
        Status == SalesOrderStatus.Confirmed ? Result.Success() : SalesErrors.NotCancellable;

    /// <summary>
    /// 取り消す:確定 → 取消。引当は、全部戻す(戻した数を、明細ごとに返す)。
    /// 在庫の引当も同じだけ戻すので、<see cref="StockAllocation.Cancel"/> からだけ呼ぶ。
    /// </summary>
    internal Result<IReadOnlyList<(Guid ProductId, int Quantity)>> Cancel()
    {
        var cancellable = CanCancel();
        if (cancellable.IsFailure)
        {
            return cancellable.Error;
        }

        var released = _lines
            .Select(line => (line.ProductId, Quantity: line.ReleaseAllocation()))
            .Where(release => release.Quantity > 0)
            .ToList();
        Status = SalesOrderStatus.Cancelled;
        return released;
    }

    /// <summary>
    /// 出荷したあとの状態にする:全部の明細を出し終えたら出荷済み、まだ残り(引当か受注残)があれば一部出荷。
    /// 出荷の確定(<see cref="Shipment.Confirm"/>)からだけ呼ぶ。受注だけを先に出荷済みにはできない。
    /// </summary>
    internal void UpdateStatusAfterShipment()
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException("出荷できるのは、確定か一部出荷の受注だけです。");
        }

        Status = _lines.All(line => line.ShippedQuantity == line.Quantity)
            ? SalesOrderStatus.Shipped
            : SalesOrderStatus.PartiallyShipped;
    }
}
