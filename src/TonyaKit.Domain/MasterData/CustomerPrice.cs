namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 得意先ごとの単価。得意先と商品の組み合わせごとの、バラ1つの税抜の値段(小数2桁まで)。
/// 無ければ、商品の標準の単価を使う(受注での使い分けは、期1-2で作る)。
/// </summary>
public sealed class CustomerPrice
{
    // 保存の仕組みが読み出すときに使う
    private CustomerPrice()
    {
    }

    private CustomerPrice(Guid id, Guid customerId, Guid productId, decimal unitPrice)
    {
        Id = id;
        CustomerId = customerId;
        ProductId = productId;
        UnitPrice = unitPrice;
    }

    public Guid Id { get; private set; }

    public Guid CustomerId { get; private set; }

    public Guid ProductId { get; private set; }

    /// <summary>この得意先への単価。バラ1つの税抜の値段。小数2桁まで。</summary>
    public decimal UnitPrice { get; private set; }

    public static Result<CustomerPrice> Create(Guid id, Guid customerId, Guid productId, decimal unitPrice)
    {
        // 得意先と商品は、画面で選ぶもので、空はプログラムのまちがい
        if (customerId == Guid.Empty)
        {
            throw new ArgumentException("得意先を渡してください。", nameof(customerId));
        }

        if (productId == Guid.Empty)
        {
            throw new ArgumentException("商品を渡してください。", nameof(productId));
        }

        if (!UnitPriceRule.IsValid(unitPrice))
        {
            return MasterDataErrors.InvalidUnitPrice;
        }

        return new CustomerPrice(id, customerId, productId, unitPrice);
    }
}
