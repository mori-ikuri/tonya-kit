using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Sales;

/// <summary>
/// 受注。得意先からの注文。
/// 状態は「下書き → 確定 → 出荷済み」。下書きは自由に直せるが、確定したら書き換えられない。
/// </summary>
public sealed class SalesOrder
{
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

    /// <summary>受注日。日本時間の日付。</summary>
    public DateOnly OrderDate { get; private set; }

    public SalesOrderStatus Status { get; private set; }

    public IReadOnlyList<SalesOrderLine> Lines => _lines;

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
    /// 明細を、渡された中身に入れ替える。下書きのときだけできる。
    /// 1行でも決まりに反していれば、何も変えずに失敗を返す。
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

    /// <summary>確定する:下書き → 確定。明細が1行以上要る。</summary>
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

        Status = SalesOrderStatus.Confirmed;
        return Result.Success();
    }

    /// <summary>
    /// 出荷済みにする:確定 → 出荷済み。
    /// 出荷の確定(<see cref="Shipment.Confirm"/>)からだけ呼ぶ。受注だけを先に出荷済みにはできない。
    /// </summary>
    internal Result MarkShipped()
    {
        if (Status != SalesOrderStatus.Confirmed)
        {
            return SalesErrors.OrderNotConfirmed;
        }

        Status = SalesOrderStatus.Shipped;
        return Result.Success();
    }
}
