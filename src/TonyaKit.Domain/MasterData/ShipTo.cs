namespace TonyaKit.Domain.MasterData;

/// <summary>納品先。届ける場所。得意先に1つ以上(得意先の住所と同じでもよい)。</summary>
public sealed class ShipTo
{
    public const int NameMaxLength = 100;

    public const int AddressMaxLength = 200;

    public const int PhoneMaxLength = 30;

    // 保存の仕組みが読み出すときに使う
    private ShipTo()
    {
        Name = null!;
        Address = null!;
    }

    private ShipTo(Guid id, Guid customerId, string name, string address, string? phone)
    {
        Id = id;
        CustomerId = customerId;
        Name = name;
        Address = address;
        Phone = phone;
    }

    public Guid Id { get; private set; }

    public Guid CustomerId { get; private set; }

    /// <summary>納品先の名前(例:本店、2号店)。</summary>
    public string Name { get; private set; }

    public string Address { get; private set; }

    public string? Phone { get; private set; }

    internal static Result<ShipTo> Create(Guid id, Guid customerId, ShipToInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (string.IsNullOrWhiteSpace(input.Name))
        {
            return MasterDataErrors.ShipToNameRequired;
        }

        if (input.Name.Trim().Length > NameMaxLength)
        {
            return MasterDataErrors.ShipToNameTooLong;
        }

        if (string.IsNullOrWhiteSpace(input.Address))
        {
            return MasterDataErrors.ShipToAddressRequired;
        }

        if (input.Address.Trim().Length > AddressMaxLength)
        {
            return MasterDataErrors.ShipToAddressTooLong;
        }

        var phone = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();
        if (phone is { Length: > PhoneMaxLength })
        {
            return MasterDataErrors.ShipToPhoneTooLong;
        }

        return new ShipTo(id, customerId, input.Name.Trim(), input.Address.Trim(), phone);
    }
}

/// <summary>納品先に入れる中身。電話は省ける。</summary>
public sealed record ShipToInput(string Name, string Address, string? Phone = null);
