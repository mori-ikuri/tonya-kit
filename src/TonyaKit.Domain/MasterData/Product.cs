namespace TonyaKit.Domain.MasterData;

/// <summary>商品。売り買いする品物。</summary>
public sealed class Product
{
    // 保存の仕組みが読み出すときに使う
    private Product()
    {
        Code = null!;
        Name = null!;
    }

    private Product(Guid id, string code, string name, TaxCategory taxCategory, decimal unitPrice, int unitsPerCase)
    {
        Id = id;
        Code = code;
        Name = name;
        TaxCategory = taxCategory;
        UnitPrice = unitPrice;
        UnitsPerCase = unitsPerCase;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public TaxCategory TaxCategory { get; private set; }

    /// <summary>標準の単価。バラ1つの税抜の値段。小数2桁まで。</summary>
    public decimal UnitPrice { get; private set; }

    /// <summary>入数。1ケースに入るバラの数(1以上)。ケースで入れた数量を、バラに換算するときに使う。</summary>
    public int UnitsPerCase { get; private set; }

    public static Result<Product> Create(
        Guid id, string code, string name, TaxCategory taxCategory, decimal unitPrice, int unitsPerCase)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return MasterDataErrors.CodeRequired;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return MasterDataErrors.NameRequired;
        }

        if (!UnitPriceRule.IsValid(unitPrice))
        {
            return MasterDataErrors.InvalidUnitPrice;
        }

        if (unitsPerCase < 1)
        {
            return MasterDataErrors.InvalidUnitsPerCase;
        }

        return new Product(id, code.Trim(), name.Trim(), taxCategory, unitPrice, unitsPerCase);
    }
}
