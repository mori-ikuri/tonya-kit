namespace TonyaKit.Infrastructure;

/// <summary>
/// 開発用の既定の値。開発の環境とテストでだけ使う。
/// compose.yaml の値と合わせてある。本番では使わない(本番は、構成の ConnectionStrings:Default で渡す)。
/// </summary>
public static class DevelopmentDefaults
{
    /// <summary>開発用の既定の接続先。利用者名とパスワードは、開発用の見本の値。</summary>
    public const string ConnectionString =
        "Host=localhost;Port=5432;Database=tonyakit_dev;Username=tonyakit;Password=tonyakit_dev_only";
}
