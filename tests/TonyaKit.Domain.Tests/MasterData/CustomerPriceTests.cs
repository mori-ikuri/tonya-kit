using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>得意先ごとの単価。得意先 × 商品ごとに、税抜・小数2桁まで。</summary>
public class CustomerPriceTests
{
    [Fact(DisplayName = "得意先と商品の組み合わせに、税抜の単価(小数2桁まで)を持てる")]
    public void Keeps_the_price_for_a_customer_and_a_product()
    {
        var customerId = Guid.CreateVersion7();
        var productId = Guid.CreateVersion7();

        var price = CustomerPrice.Create(Guid.CreateVersion7(), customerId, productId, 85.25m);

        Assert.True(price.IsSuccess, price.Error?.Message);
        Assert.Equal(customerId, price.Value.CustomerId);
        Assert.Equal(productId, price.Value.ProductId);
        Assert.Equal(85.25m, price.Value.UnitPrice);
    }

    [Theory(DisplayName = "単価は、商品の単価と同じ決まり(0以上・小数2桁まで)")]
    [InlineData("-1")]
    [InlineData("85.255")]
    public void Price_follows_the_unit_price_rule(string unitPrice)
    {
        var price = CustomerPrice.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            decimal.Parse(unitPrice, System.Globalization.CultureInfo.InvariantCulture));

        Assert.Equal(MasterDataErrors.InvalidUnitPrice, price.Error);
    }

    [Fact(DisplayName = "得意先か商品が空なのは、プログラムのまちがい(例外)")]
    public void Missing_customer_or_product_is_a_programming_error()
    {
        Assert.Throws<ArgumentException>(() => CustomerPrice.Create(Guid.CreateVersion7(), Guid.Empty, Guid.CreateVersion7(), 1m));
        Assert.Throws<ArgumentException>(() => CustomerPrice.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.Empty, 1m));
    }
}
