namespace TonyaKit.Domain.MasterData;

/// <summary>
/// 得意先。売る相手の会社。請求の形(締め・都度)・締日・回収の期日・請求先の住所と、納品先(1つ以上)を持つ。
/// </summary>
public sealed class Customer
{
    /// <summary>請求先の住所の、いちばん長い文字数(納品先の住所と同じ)。</summary>
    public const int BillingAddressMaxLength = ShipTo.AddressMaxLength;

    private readonly List<ShipTo> _shipTos = [];

    // 保存の仕組みが読み出すときに使う
    private Customer()
    {
        Code = null!;
        Name = null!;
        CollectionDue = null!;
    }

    private Customer(
        Guid id,
        string code,
        string name,
        BillingMethod billingMethod,
        DayOfMonth? closingDay,
        CollectionDue collectionDue,
        string? billingAddress)
    {
        Id = id;
        Code = code;
        Name = name;
        BillingMethod = billingMethod;
        ClosingDay = closingDay;
        CollectionDue = collectionDue;
        BillingAddress = billingAddress;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    /// <summary>請求の形(締め請求か、都度請求か)。</summary>
    public BillingMethod BillingMethod { get; private set; }

    /// <summary>締日。締め請求のときだけ持つ(都度請求は null)。</summary>
    public DayOfMonth? ClosingDay { get; private set; }

    /// <summary>回収の期日(例:翌月の末日)。</summary>
    public CollectionDue CollectionDue { get; private set; }

    /// <summary>請求先の住所(請求書の宛名に載せる)。無くてもよい(無ければ、宛名は名前だけ)。</summary>
    public string? BillingAddress { get; private set; }

    /// <summary>納品先(1つ以上)。</summary>
    public IReadOnlyList<ShipTo> ShipTos => _shipTos;

    /// <summary>得意先を作る。納品先は1つ以上なので、はじめの1つも渡す(あとから <see cref="AddShipTo"/> で足せる)。</summary>
    public static Result<Customer> Create(Guid id, CustomerInput input, Guid shipToId, ShipToInput shipTo)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(shipTo);

        if (string.IsNullOrWhiteSpace(input.Code))
        {
            return MasterDataErrors.CodeRequired;
        }

        if (string.IsNullOrWhiteSpace(input.Name))
        {
            return MasterDataErrors.NameRequired;
        }

        var billing = ValidateBilling(input);
        if (billing.IsFailure)
        {
            return billing.Error;
        }

        var billingAddress = NormalizeBillingAddress(input.BillingAddress);
        if (billingAddress.IsFailure)
        {
            return billingAddress.Error;
        }

        var customer = new Customer(
            id,
            input.Code.Trim(),
            input.Name.Trim(),
            input.BillingMethod,
            input.ClosingDay,
            input.CollectionDue,
            billingAddress.Value);
        var added = customer.AddShipTo(shipToId, shipTo);
        if (added.IsFailure)
        {
            return added.Error;
        }

        return customer;
    }

    /// <summary>納品先を足す。</summary>
    public Result<ShipTo> AddShipTo(Guid id, ShipToInput input)
    {
        var shipTo = ShipTo.Create(id, Id, input);
        if (shipTo.IsFailure)
        {
            return shipTo.Error;
        }

        _shipTos.Add(shipTo.Value);
        return shipTo.Value;
    }

    /// <summary>請求先の住所を変える(空にもできる。空なら、請求書の宛名は名前だけ)。</summary>
    public Result ChangeBillingAddress(string? billingAddress)
    {
        var normalized = NormalizeBillingAddress(billingAddress);
        if (normalized.IsFailure)
        {
            return normalized.Error;
        }

        BillingAddress = normalized.Value;
        return Result.Success();
    }

    /// <summary>請求先の住所の前後の空白を除く。空白だけなら、無いものとする。長すぎれば失敗。</summary>
    private static Result<string?> NormalizeBillingAddress(string? billingAddress)
    {
        if (string.IsNullOrWhiteSpace(billingAddress))
        {
            return (string?)null;
        }

        var trimmed = billingAddress.Trim();
        if (trimmed.Length > BillingAddressMaxLength)
        {
            return MasterDataErrors.BillingAddressTooLong;
        }

        return trimmed;
    }

    private static Result ValidateBilling(CustomerInput input)
    {
        if (!Enum.IsDefined(input.BillingMethod))
        {
            return MasterDataErrors.InvalidBillingMethod;
        }

        // 締日は、締め請求のときだけ持つ
        if (input.BillingMethod == BillingMethod.Closing)
        {
            if (input.ClosingDay is not { } closingDay)
            {
                return MasterDataErrors.ClosingDayRequired;
            }

            if (!closingDay.IsValid)
            {
                return MasterDataErrors.InvalidDayOfMonth;
            }
        }
        else if (input.ClosingDay is not null)
        {
            return MasterDataErrors.ClosingDayNotForPerSale;
        }

        if (input.CollectionDue is not { } due)
        {
            return MasterDataErrors.CollectionDueRequired;
        }

        if (due.MonthsAfter is < 0 or > CollectionDue.MaxMonthsAfter)
        {
            return MasterDataErrors.InvalidCollectionMonths;
        }

        if (!due.Day.IsValid)
        {
            return MasterDataErrors.InvalidDayOfMonth;
        }

        // 締めの日の月のうちに回収するなら、締めの日より後の日にする(例:20日締め・当月の末日)
        if (due.MonthsAfter == 0 && input.ClosingDay is { } closing && due.Day.Value <= closing.Value)
        {
            return MasterDataErrors.CollectionDueNotAfterClosing;
        }

        return Result.Success();
    }
}

/// <summary>得意先に入れる中身。締日は、締め請求のときだけ入れる(都度請求は null)。請求先の住所は、無くてもよい。</summary>
public sealed record CustomerInput(
    string Code,
    string Name,
    BillingMethod BillingMethod,
    DayOfMonth? ClosingDay,
    CollectionDue CollectionDue,
    string? BillingAddress = null);
