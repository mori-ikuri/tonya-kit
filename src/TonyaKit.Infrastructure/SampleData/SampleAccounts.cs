namespace TonyaKit.Infrastructure.SampleData;

/// <summary>
/// 見本の利用者。開発の環境のDBにだけ入る。
/// パスワードは、開発用と分かる見本の値で、本番では使わない。
/// </summary>
public static class SampleAccounts
{
    /// <summary>見本の利用者に共通の、開発用のパスワード。</summary>
    public const string Password = "Tonya-dev-0000";

    /// <summary>事務。事務のアプリに入れる。</summary>
    public const string Office = "office";

    /// <summary>倉庫。倉庫のアプリに入れる。</summary>
    public const string Warehouse = "warehouse";

    /// <summary>管理者。事務のアプリに入れる。</summary>
    public const string Admin = "admin";

    /// <summary>取引先(得意先Aの担当)。取引先の窓口に入れる。</summary>
    public const string PartnerA = "partner-a";

    /// <summary>取引先(得意先Bの担当)。取引先の窓口に入れる。</summary>
    public const string PartnerB = "partner-b";
}
