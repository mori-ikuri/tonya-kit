namespace TonyaKit.Infrastructure.Files;

/// <summary>
/// 書類のファイルの置き場所の構成。構成の FileStore:Root(環境変数なら FileStore__Root)に、フォルダの場所を書く。
/// 開発の環境で、構成が無ければ <see cref="DevelopmentDefaults.FileStoreRoot"/> を使う。開発の環境のほかでは、構成が要る。
/// </summary>
public static class FileStoreSettings
{
    /// <summary>構成の名前。</summary>
    public const string ConfigurationKey = "FileStore:Root";

    /// <summary>環境変数で渡すときの名前。</summary>
    public const string EnvironmentVariable = "FileStore__Root";
}
