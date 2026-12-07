namespace TonyaKit.Application.Documents;

/// <summary>
/// 書類のファイルの本体を置く口(差し替えられる)。既定は、手元のフォルダに置く(Infrastructure の LocalFileStore)。
/// ファイルは、中身の SHA-256 を名前(キー)にして置く。同じ中身は1つだけ置かれ、置いたファイルは書き換えない。
/// 消す操作は用意しない。
/// </summary>
public interface IFileStore
{
    /// <summary>
    /// 中身を置く。キーは、中身の SHA-256(16進の小文字64文字)。
    /// 同じキーのファイルが、もう置いてあれば、何もしない(中身が同じなので)。
    /// </summary>
    Task SaveAsync(string sha256, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default);

    /// <summary>中身を読む。置いていなければ null。</summary>
    Task<byte[]?> ReadAsync(string sha256, CancellationToken cancellationToken = default);
}
