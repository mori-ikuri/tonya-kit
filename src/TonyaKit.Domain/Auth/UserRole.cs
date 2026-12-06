namespace TonyaKit.Domain.Auth;

/// <summary>利用者の役。役ごとに、使えるアプリが決まる。</summary>
public static class UserRole
{
    /// <summary>事務。</summary>
    public const string Office = "Office";

    /// <summary>経理。</summary>
    public const string Accounting = "Accounting";

    /// <summary>営業。</summary>
    public const string Sales = "Sales";

    /// <summary>管理者。</summary>
    public const string Admin = "Admin";

    /// <summary>倉庫。</summary>
    public const string Warehouse = "Warehouse";

    /// <summary>取引先。得意先に結びつく。</summary>
    public const string Partner = "Partner";

    public static IReadOnlyList<string> All { get; } =
        [Office, Accounting, Sales, Admin, Warehouse, Partner];
}
