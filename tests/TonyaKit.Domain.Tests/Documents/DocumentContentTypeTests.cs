using System.Text;
using TonyaKit.Domain.Documents;

namespace TonyaKit.Domain.Tests.Documents;

/// <summary>
/// 受け取る書類の中身の種類(期1-4)。PDF と画像(PNG・JPEG)だけを、中身の頭のバイトで見分ける。
/// ファイル名や、送ってきた側の言う種類は見ない(ここには渡さない)。
/// </summary>
public class DocumentContentTypeTests
{
    public static TheoryData<string, byte[], string> Supported => new()
    {
        { "PDF", Bytes("%PDF-1.7\n%見本\n1 0 obj\n"), DocumentContentType.Pdf },
        { "PDF の印だけ", Bytes("%PDF-"), DocumentContentType.Pdf },
        { "PNG", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52], DocumentContentType.Png },
        { "JPEG(JFIF)", [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46], DocumentContentType.Jpeg },
        { "JPEG(Exif)", [0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x18, 0x45, 0x78, 0x69, 0x66], DocumentContentType.Jpeg },
    };

    public static TheoryData<string, byte[]> Unsupported => new()
    {
        { "空のファイル", [] },
        { "HTML", Bytes("<!DOCTYPE html><html><body><script>alert(1)</script></body></html>") },
        { "名前と種類だけ PDF の HTML(中身は HTML)", Bytes("<html><body>%PDF-1.7</body></html>") },
        { "SVG の画像(スクリプトを持てる)", Bytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>") },
        { "ただの文字", Bytes("注文書です") },
        { "前に空白のある PDF の印", Bytes(" %PDF-1.7") },
        { "前に BOM のある PDF の印", [0xEF, 0xBB, 0xBF, .. Bytes("%PDF-1.7")] },
        { "「-」の無い PDF の印", Bytes("%PDF1.7") },
        { "小文字の pdf の印", Bytes("%pdf-1.7") },
        { "PNG の印の7バイトまで", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A] },
        { "PNG の印の終わりが違う", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0B] },
        { "JPEG の印の2バイトまで", [0xFF, 0xD8] },
        { "GIF の画像", Bytes("GIF89a") },
        { "ZIP", [0x50, 0x4B, 0x03, 0x04] },
    };

    [Theory(DisplayName = "PDF・PNG・JPEG は、中身の頭のバイトで見分け、その種類を返す")]
    [MemberData(nameof(Supported))]
    public void Supported_contents_are_detected(string because, byte[] content, string expected)
    {
        // 落ちたときに、どの中身かが分かるように、名前といっしょに比べる
        Assert.Equal((because, expected), (because, DocumentContentType.Detect(content)));
    }

    [Theory(DisplayName = "PDF でも画像(PNG・JPEG)でもない中身(空・HTML・SVG・印の欠けたもの・印の前に何かあるもの)は、種類を返さない(null)")]
    [MemberData(nameof(Unsupported))]
    public void Other_contents_are_not_detected(string because, byte[] content)
    {
        Assert.Equal((because, (string?)null), (because, DocumentContentType.Detect(content)));
    }

    [Fact(DisplayName = "種類は、ブラウザに返すときの名前(MIME の型)で表す")]
    public void Types_are_mime_types()
    {
        Assert.Equal(
            ["application/pdf", "image/png", "image/jpeg"],
            [DocumentContentType.Pdf, DocumentContentType.Png, DocumentContentType.Jpeg]);
    }

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
