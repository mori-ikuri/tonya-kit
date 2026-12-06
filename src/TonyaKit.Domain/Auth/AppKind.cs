namespace TonyaKit.Domain.Auth;

/// <summary>アプリの種類。使う人ごとに3つに分かれている。</summary>
public enum AppKind
{
    /// <summary>事務のアプリ。</summary>
    Office = 1,

    /// <summary>倉庫のアプリ。</summary>
    Warehouse = 2,

    /// <summary>取引先の窓口。</summary>
    Portal = 3,
}
