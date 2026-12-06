namespace TonyaKit.Domain.MasterData;

/// <summary>得意先。売る相手の会社。</summary>
public sealed class Customer
{
    // 保存の仕組みが読み出すときに使う
    private Customer()
    {
        Code = null!;
        Name = null!;
    }

    private Customer(Guid id, string code, string name)
    {
        Id = id;
        Code = code;
        Name = name;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public static Result<Customer> Create(Guid id, string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return MasterDataErrors.CodeRequired;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return MasterDataErrors.NameRequired;
        }

        return new Customer(id, code.Trim(), name.Trim());
    }
}
