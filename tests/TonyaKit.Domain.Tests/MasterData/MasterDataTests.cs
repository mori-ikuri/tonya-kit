using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>マスタ(得意先・商品・会社の設定)を作るときの決まり。</summary>
public class MasterDataTests
{
    [Fact(DisplayName = "得意先は、コードと名前があれば作れる(前後の空白は落とす)")]
    public void Customer_Create_TrimsCodeAndName()
    {
        var result = Customer.Create(
            Guid.CreateVersion7(), CustomerTests.Input() with { Code = " C0001 ", Name = " 見本の店 " }, Guid.CreateVersion7(), CustomerTests.MainShipTo);

        Assert.True(result.IsSuccess);
        Assert.Equal("C0001", result.Value.Code);
        Assert.Equal("見本の店", result.Value.Name);
    }

    [Theory(DisplayName = "コードか名前が空の得意先は作れない")]
    [InlineData("", "見本の店", "master_data.code_required")]
    [InlineData("C0001", " ", "master_data.name_required")]
    public void Customer_Create_WithoutCodeOrName_Fails(string code, string name, string expectedErrorCode)
    {
        var result = Customer.Create(
            Guid.CreateVersion7(), CustomerTests.Input() with { Code = code, Name = name }, Guid.CreateVersion7(), CustomerTests.MainShipTo);

        Assert.True(result.IsFailure);
        Assert.Equal(expectedErrorCode, result.Error.Code);
    }

    [Fact(DisplayName = "商品は、税率の区分と、小数2桁までの単価と、入数を持てる")]
    public void Product_Create_KeepsTaxCategoryUnitPriceAndUnitsPerCase()
    {
        var result = Product.Create(Guid.CreateVersion7(), "P0001", "緑茶 500ml", TaxCategory.Reduced, 89.5m, 24);

        Assert.True(result.IsSuccess);
        Assert.Equal(TaxCategory.Reduced, result.Value.TaxCategory);
        Assert.Equal(89.5m, result.Value.UnitPrice);
        Assert.Equal(24, result.Value.UnitsPerCase);
    }

    [Theory(DisplayName = "入数は1以上(バラだけで売る商品は、入数1)")]
    [InlineData(1, true)]
    [InlineData(48, true)]
    [InlineData(0, false)]
    [InlineData(-6, false)]
    public void Product_UnitsPerCase_MustBeAtLeastOne(int unitsPerCase, bool accepted)
    {
        var result = Product.Create(Guid.CreateVersion7(), "P0001", "緑茶 500ml", TaxCategory.Reduced, 89.5m, unitsPerCase);

        Assert.Equal(accepted, result.IsSuccess);
        if (!accepted)
        {
            Assert.Equal(MasterDataErrors.InvalidUnitsPerCase, result.Error);
        }
    }

    [Theory(DisplayName = "単価は0以上で、小数は2桁まで")]
    [InlineData("0", true)]
    [InlineData("89.5", true)]
    [InlineData("89.55", true)]
    [InlineData("89.555", false)]
    [InlineData("-0.01", false)]
    public void UnitPriceRule_IsValid(string unitPrice, bool expected)
    {
        var value = decimal.Parse(unitPrice, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(expected, UnitPriceRule.IsValid(value));
    }

    [Fact(DisplayName = "単価が決まりに反する商品は作れない")]
    public void Product_Create_WithInvalidUnitPrice_Fails()
    {
        var result = Product.Create(Guid.CreateVersion7(), "P0001", "緑茶 500ml", TaxCategory.Reduced, -1m, 24);

        Assert.Equal(MasterDataErrors.InvalidUnitPrice, result.Error);
    }

    [Fact(DisplayName = "会社の設定は、会社名がなければ作れない")]
    public void CompanySettings_Create_RequiresName()
    {
        Assert.True(CompanySettings.Create(Guid.CreateVersion7(), new("見本の会社")).IsSuccess);
        Assert.Equal(MasterDataErrors.NameRequired, CompanySettings.Create(Guid.CreateVersion7(), new("")).Error);
    }
}
