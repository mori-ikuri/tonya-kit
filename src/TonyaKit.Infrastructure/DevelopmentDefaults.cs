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

    /// <summary>
    /// 開発の環境の、書類のファイルの既定の置き場所。git に入らないように、リポジトリの外の、
    /// 利用者ごとのアプリのデータの場所にする(Windows は %LOCALAPPDATA%\TonyaKit\files、Linux は ~/.local/share/TonyaKit/files)。
    /// 3つのアプリと開発の道具が、同じ場所を使う。
    /// </summary>
    public static string FileStoreRoot
    {
        get
        {
            var localData = Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            if (string.IsNullOrEmpty(localData))
            {
                throw new InvalidOperationException(
                    "書類のファイルの既定の置き場所を決められません。構成の FileStore:Root(環境変数なら FileStore__Root)で渡してください。");
            }

            return Path.Combine(localData, "TonyaKit", "files");
        }
    }
}
