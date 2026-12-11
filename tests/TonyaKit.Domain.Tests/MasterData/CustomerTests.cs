using TonyaKit.Domain.MasterData;

namespace TonyaKit.Domain.Tests.MasterData;

/// <summary>得意先の、請求の形(締め・都度)・締日・回収の期日・請求先の住所・納品先(1つ以上)。</summary>
public class CustomerTests
{
    internal static readonly ShipToInput MainShipTo = new(" 本店 ", " 〒000-0000 架空県みなも市東町1-1 ", " 000-0000-0000 ");

    [Fact(DisplayName = "締め請求の得意先は、締日と回収の期日を持つ(20日締め・翌月の末日)")]
    public void Closing_customer_keeps_closing_day_and_collection_due()
    {
        var customer = Create(Input());

        Assert.Equal(BillingMethod.Closing, customer.BillingMethod);
        Assert.Equal(DayOfMonth.Of(20).Value, customer.ClosingDay);
        Assert.Equal(new CollectionDue(1, DayOfMonth.EndOfMonth), customer.CollectionDue);
        Assert.Equal("翌月の末日", customer.CollectionDue.ToString());
    }

    [Fact(DisplayName = "末日締めにできる")]
    public void Closing_day_can_be_the_end_of_month()
    {
        var customer = Create(Input() with { ClosingDay = DayOfMonth.EndOfMonth });

        Assert.True(customer.ClosingDay!.Value.IsEndOfMonth);
    }

    [Fact(DisplayName = "都度請求の得意先は、締日を持たない(回収の期日は持つ)")]
    public void Per_sale_customer_has_no_closing_day()
    {
        var customer = Create(Input() with { BillingMethod = BillingMethod.PerSale, ClosingDay = null });

        Assert.Equal(BillingMethod.PerSale, customer.BillingMethod);
        Assert.Null(customer.ClosingDay);
        Assert.Equal(CollectionDue.EndOfNextMonth, customer.CollectionDue);
    }

    [Fact(DisplayName = "締めの日の月のうちに回収する形(20日締め・当月の末日)も持てる")]
    public void Collection_in_the_closing_month_after_the_closing_day_is_accepted()
    {
        var customer = Create(Input() with { CollectionDue = new CollectionDue(0, DayOfMonth.EndOfMonth) });

        Assert.Equal("当月の末日", customer.CollectionDue.ToString());
    }

    public static TheoryData<string, CustomerInput, Error> InvalidBillings => new()
    {
        { "請求の形が無い", Input() with { BillingMethod = (BillingMethod)9 }, MasterDataErrors.InvalidBillingMethod },
        { "締め請求なのに締日が無い", Input() with { ClosingDay = null }, MasterDataErrors.ClosingDayRequired },
        { "締日が決まりに合わない(既定の値)", Input() with { ClosingDay = default(DayOfMonth) }, MasterDataErrors.InvalidDayOfMonth },
        {
            "都度請求なのに締日がある",
            Input() with { BillingMethod = BillingMethod.PerSale },
            MasterDataErrors.ClosingDayNotForPerSale
        },
        { "回収の期日が無い", Input() with { CollectionDue = null! }, MasterDataErrors.CollectionDueRequired },
        {
            "回収の月が前",
            Input() with { CollectionDue = new CollectionDue(-1, DayOfMonth.EndOfMonth) },
            MasterDataErrors.InvalidCollectionMonths
        },
        {
            "回収の月が先すぎる",
            Input() with { CollectionDue = new CollectionDue(13, DayOfMonth.EndOfMonth) },
            MasterDataErrors.InvalidCollectionMonths
        },
        {
            "回収の日が決まりに合わない(既定の値)",
            Input() with { CollectionDue = new CollectionDue(1, default) },
            MasterDataErrors.InvalidDayOfMonth
        },
        {
            "締めの日の月のうちに、締日より前に回収する",
            Input() with { CollectionDue = new CollectionDue(0, DayOfMonth.Of(10).Value) },
            MasterDataErrors.CollectionDueNotAfterClosing
        },
        {
            "締めの日の月のうちに、締日と同じ日に回収する",
            Input() with { CollectionDue = new CollectionDue(0, DayOfMonth.Of(20).Value) },
            MasterDataErrors.CollectionDueNotAfterClosing
        },
    };

    [Theory(DisplayName = "請求の形・締日・回収の期日が決まりに合わなければ、理由つきで作れない")]
    [MemberData(nameof(InvalidBillings))]
    public void Invalid_billing_is_rejected(string reason, CustomerInput input, Error expected)
    {
        var result = Customer.Create(Guid.CreateVersion7(), input, Guid.CreateVersion7(), MainShipTo);

        Assert.True(result.IsFailure, reason);
        Assert.Equal(expected, result.Error);
    }

    [Fact(DisplayName = "回収の月は、12か月あとまで持てる")]
    public void Collection_up_to_twelve_months_after_is_accepted()
    {
        var customer = Create(Input() with { CollectionDue = new CollectionDue(12, DayOfMonth.Of(10).Value) });

        Assert.Equal("12か月あとの10日", customer.CollectionDue.ToString());
    }

    [Fact(DisplayName = "納品先は、得意先を作るときに1つ目を持ち、あとから足せる(前後の空白は落とす)")]
    public void Ship_tos_start_with_one_and_can_be_added()
    {
        var shipToId = Guid.CreateVersion7();
        var customer = Customer.Create(Guid.CreateVersion7(), Input(), shipToId, MainShipTo).Value;

        var main = Assert.Single(customer.ShipTos);
        Assert.Equal(shipToId, main.Id);
        Assert.Equal(customer.Id, main.CustomerId);
        Assert.Equal("本店", main.Name);
        Assert.Equal("〒000-0000 架空県みなも市東町1-1", main.Address);
        Assert.Equal("000-0000-0000", main.Phone);

        var added = customer.AddShipTo(Guid.CreateVersion7(), new ShipToInput("2号店", "〒000-0000 架空県みなも市北町4-2", "  "));

        Assert.True(added.IsSuccess, added.Error?.Message);
        Assert.Equal(["本店", "2号店"], customer.ShipTos.Select(shipTo => shipTo.Name));
        Assert.Null(added.Value.Phone);
        Assert.Equal(customer.Id, added.Value.CustomerId);
    }

    public static TheoryData<string, ShipToInput, Error> InvalidShipTos => new()
    {
        { "名前が空", new ShipToInput(" ", "架空県みなも市"), MasterDataErrors.ShipToNameRequired },
        { "名前が長すぎる", new ShipToInput(new string('店', 101), "架空県みなも市"), MasterDataErrors.ShipToNameTooLong },
        { "住所が空", new ShipToInput("本店", ""), MasterDataErrors.ShipToAddressRequired },
        { "住所が長すぎる", new ShipToInput("本店", new string('町', 201)), MasterDataErrors.ShipToAddressTooLong },
        { "電話が長すぎる", new ShipToInput("本店", "架空県みなも市", new string('0', 31)), MasterDataErrors.ShipToPhoneTooLong },
    };

    [Theory(DisplayName = "納品先は、名前と住所が要る。決まりに合わなければ、得意先も作れない")]
    [MemberData(nameof(InvalidShipTos))]
    public void Invalid_ship_to_is_rejected(string reason, ShipToInput shipTo, Error expected)
    {
        var created = Customer.Create(Guid.CreateVersion7(), Input(), Guid.CreateVersion7(), shipTo);
        Assert.True(created.IsFailure, reason);
        Assert.Equal(expected, created.Error);

        // あとから足すときも、同じ決まり。足せなければ、納品先は増えない
        var customer = Create(Input());
        Assert.Equal(expected, customer.AddShipTo(Guid.CreateVersion7(), shipTo).Error);
        Assert.Single(customer.ShipTos);
    }

    [Theory(DisplayName = "請求先の住所は、無くてもよい。あれば前後の空白を落として持ち、空白だけなら無いものとする")]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(" 〒000-0000 架空県みなも市東町1-1 ", "〒000-0000 架空県みなも市東町1-1")]
    public void Billing_address_is_optional_and_trimmed(string? input, string? expected)
    {
        var customer = Create(Input() with { BillingAddress = input });

        Assert.Equal(expected, customer.BillingAddress);
    }

    [Fact(DisplayName = "請求先の住所は、200文字まで。長すぎれば、得意先を作れない")]
    public void Too_long_billing_address_is_rejected_on_create()
    {
        Assert.Equal(200, Customer.BillingAddressMaxLength);
        Create(Input() with { BillingAddress = new string('町', Customer.BillingAddressMaxLength) });

        var created = Customer.Create(
            Guid.CreateVersion7(),
            Input() with { BillingAddress = new string('町', Customer.BillingAddressMaxLength + 1) },
            Guid.CreateVersion7(),
            MainShipTo);

        Assert.True(created.IsFailure);
        Assert.Equal(MasterDataErrors.BillingAddressTooLong, created.Error);
    }

    [Fact(DisplayName = "請求先の住所は、あとから変えられ、空にもできる。長すぎれば変わらない")]
    public void Billing_address_can_be_changed_and_cleared()
    {
        var customer = Create(Input());
        Assert.Null(customer.BillingAddress);

        Assert.True(customer.ChangeBillingAddress(" 〒000-0000 架空県みなも市南町2-2 ").IsSuccess);
        Assert.Equal("〒000-0000 架空県みなも市南町2-2", customer.BillingAddress);

        var tooLong = customer.ChangeBillingAddress(new string('町', Customer.BillingAddressMaxLength + 1));
        Assert.Equal(MasterDataErrors.BillingAddressTooLong, tooLong.Error);
        Assert.Equal("〒000-0000 架空県みなも市南町2-2", customer.BillingAddress);

        Assert.True(customer.ChangeBillingAddress("  ").IsSuccess);
        Assert.Null(customer.BillingAddress);
    }

    /// <summary>決まりに合う得意先の中身(20日締め・翌月の末日)。</summary>
    internal static CustomerInput Input() => new(
        "C0001",
        "見本の店",
        BillingMethod.Closing,
        DayOfMonth.Of(20).Value,
        CollectionDue.EndOfNextMonth);

    private static Customer Create(CustomerInput input)
    {
        var created = Customer.Create(Guid.CreateVersion7(), input, Guid.CreateVersion7(), MainShipTo);
        Assert.True(created.IsSuccess, created.Error?.Message);
        return created.Value;
    }
}
