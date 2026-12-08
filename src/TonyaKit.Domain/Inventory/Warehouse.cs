namespace TonyaKit.Domain.Inventory;

/// <summary>倉庫。在庫を置く場所。中に棚(Location)を持つ。</summary>
public sealed class Warehouse
{
    public const int CodeMaxLength = 20;

    public const int NameMaxLength = 100;

    private readonly List<Location> _locations = [];

    // 保存の仕組みが読み出すときに使う
    private Warehouse()
    {
        Code = null!;
        Name = null!;
    }

    private Warehouse(Guid id, string code, string name)
    {
        Id = id;
        Code = code;
        Name = name;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    /// <summary>棚(倉庫の中の置き場)。</summary>
    public IReadOnlyList<Location> Locations => _locations;

    public static Result<Warehouse> Create(Guid id, string code, string name)
    {
        var validated = ValidateCode(code);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return InventoryErrors.NameRequired;
        }

        if (name.Trim().Length > NameMaxLength)
        {
            return InventoryErrors.NameTooLong;
        }

        return new Warehouse(id, code.Trim(), name.Trim());
    }

    /// <summary>棚を足す。同じ倉庫の中で、棚のコードは重ならない。</summary>
    public Result<Location> AddLocation(Guid id, string code)
    {
        var validated = ValidateCode(code);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        if (_locations.Any(location => location.Code == code.Trim()))
        {
            return InventoryErrors.DuplicateLocationCode;
        }

        var location = new Location(id, Id, code.Trim());
        _locations.Add(location);
        return location;
    }

    internal static Result ValidateCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return InventoryErrors.CodeRequired;
        }

        if (code.Trim().Length > CodeMaxLength)
        {
            return InventoryErrors.CodeTooLong;
        }

        return Result.Success();
    }
}
