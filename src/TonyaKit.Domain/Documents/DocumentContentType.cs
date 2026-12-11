namespace TonyaKit.Domain.Documents;

/// <summary>
/// 受け取る書類(注文書・仕入先の請求書)のファイルの中身の種類。受け取るのは、PDF と画像(PNG・JPEG)だけ。
/// 種類は、中身の頭のバイト(ファイルの形ごとに決まった印)で決める。ファイル名の拡張子や、送ってきた側(ブラウザなど)の言う種類は信じない
/// (HTML などを PDF や画像と偽って入れられると、開いたときに、事務のアプリの中でスクリプトが動きうるため)。
/// 書類の差し替えと、注文書の取り込みが使う。
/// </summary>
public static class DocumentContentType
{
    /// <summary>PDF。</summary>
    public const string Pdf = "application/pdf";

    /// <summary>PNG の画像。</summary>
    public const string Png = "image/png";

    /// <summary>JPEG の画像。</summary>
    public const string Jpeg = "image/jpeg";

    // PDF は「%PDF-」で始まる(このあとに、版の番号が続く。例:%PDF-1.7)
    private static ReadOnlySpan<byte> PdfSignature => "%PDF-"u8;

    // PNG は、決まった8バイトで始まる
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    // JPEG は、画像の始まりの印(FF D8)と、次の印の頭(FF)で始まる
    private static ReadOnlySpan<byte> JpegSignature => [0xFF, 0xD8, 0xFF];

    /// <summary>
    /// 中身の頭のバイトから、種類(<see cref="Pdf"/>・<see cref="Png"/>・<see cref="Jpeg"/>)を決める。
    /// どれでもなければ(空のファイルも)、null を返す。印は、中身のいちばん頭に無ければならない(前に空白などがあれば、どれでもない)。
    /// </summary>
    public static string? Detect(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith(PdfSignature))
        {
            return Pdf;
        }

        if (content.StartsWith(PngSignature))
        {
            return Png;
        }

        if (content.StartsWith(JpegSignature))
        {
            return Jpeg;
        }

        return null;
    }
}
