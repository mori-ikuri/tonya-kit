using TonyaKit.Application.Documents;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Infrastructure.Files;

/// <summary>
/// 書類のファイルを、手元のフォルダに置く(<see cref="IFileStore"/> の既定の実装)。
/// ファイルの名前は、中身の SHA-256。「置き場所/はじめの2文字/SHA-256」に置く(1つのフォルダに、ファイルが増えすぎないように)。
/// 置いたファイルは、書き換えない。同じ中身が、もう置いてあれば、何もしない。
/// </summary>
internal sealed class LocalFileStore(string root) : IFileStore
{
    /// <summary>置き場所(フォルダ)。無ければ、初めて置くときに作る。</summary>
    public string Root { get; } = root;

    public async Task SaveAsync(string sha256, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default)
    {
        var path = PathOf(sha256);
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // 読む側が、書いている途中のファイルを読まないように、別の名前で書いてから、名前を変える
        var temporary = $"{path}.{Guid.NewGuid():N}.writing";
        try
        {
            await File.WriteAllBytesAsync(temporary, content, cancellationToken);
            try
            {
                File.Move(temporary, path, overwrite: false);
            }
            catch (IOException) when (File.Exists(path))
            {
                // 同じ時に、ほかで同じ中身を置いた。中身は同じなので、それを使う
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async Task<byte[]?> ReadAsync(string sha256, CancellationToken cancellationToken = default)
    {
        var path = PathOf(sha256);
        try
        {
            return await File.ReadAllBytesAsync(path, cancellationToken);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>キーから、ファイルの場所を出す。キーの形を確かめてから使う(置き場所の外を指されないように)。</summary>
    private string PathOf(string sha256)
    {
        if (!StoredDocumentVersion.IsSha256Hex(sha256))
        {
            throw new ArgumentException("キーは、SHA-256 の16進(小文字64文字)にしてください。", nameof(sha256));
        }

        return Path.Combine(Root, sha256[..2], sha256);
    }
}
