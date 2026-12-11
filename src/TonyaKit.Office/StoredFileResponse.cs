using Microsoft.Net.Http.Headers;
using TonyaKit.Application;
using TonyaKit.Application.Documents;
using TonyaKit.Domain;

namespace TonyaKit.Office;

/// <summary>
/// 保存した書類のファイルを、ブラウザに返す形。請求書の写しを開く口と、保存した書類の版のファイルを開く口が、同じ形で返す。
/// ・中身の種類は、許したもの(PDF・PNG・JPEG・HTML)だけを、そのまま返して、ブラウザの中で開く(inline)。
///   ほかは、application/octet-stream の添付(attachment)で返し、ブラウザの中では開かない(ダウンロードになる)。
/// ・HTML には、スクリプトも外の読み込みも動かさない CSP を付ける。書類の種類(自社の写しか、受け取った書類か)では分けない。
///   PDF と画像には付けない(ブラウザの PDF の表示を止めないため。PDF と画像の中身は、スクリプトとしては動かない)。
/// ・どれにも、中身の種類をブラウザに推し量らせない(nosniff)・手元に残させない(no-store)の印を付ける。
/// ・ファイル名は、日本語でも壊れないように、Content-Disposition の filename* に入れる。
/// 開く前のハッシュ値の確かめは、<see cref="StoredDocumentService.OpenAsync"/> がする(合わなければ、中身を返さない)。
/// </summary>
internal static class StoredFileResponse
{
    /// <summary>HTML の中で、スクリプトも外の読み込みも動かさない(見た目の style だけを許す)。</summary>
    public const string HtmlContentSecurityPolicy =
        "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'";

    /// <summary>許していない種類を返すときの、中身の種類(ブラウザの中では開かせない)。</summary>
    public const string AttachmentContentType = "application/octet-stream";

    private const string Html = "text/html";

    /// <summary>そのまま返して、ブラウザの中で開く種類(受け取る書類の PDF・PNG・JPEG と、自社の写しの HTML)。</summary>
    private static readonly HashSet<string> InlineMediaTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/pdf",
        "image/png",
        "image/jpeg",
        Html,
    };

    /// <summary>
    /// 開いたファイルを返す。無い書類・無い版は 404。ファイルが無い・書き換えられていた(ハッシュ値が合わない)ときは、
    /// 中身を返さずに、理由の文を 500 で返す。
    /// </summary>
    public static IResult Of(Result<StoredDocumentFile> opened, HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (opened.IsFailure)
        {
            return opened.Error == ApplicationErrors.StoredDocumentNotFound
                ? Results.NotFound()
                : Results.Content(
                    opened.Error.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status500InternalServerError);
        }

        var file = opened.Value;
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.CacheControl = "no-store";

        var mediaType = MediaTypeOf(file.ContentType);
        if (mediaType is null || !InlineMediaTypes.Contains(mediaType))
        {
            headers.ContentDisposition = Disposition("attachment", file.FileName);
            return Results.File(file.Content, AttachmentContentType);
        }

        if (string.Equals(mediaType, Html, StringComparison.OrdinalIgnoreCase))
        {
            headers.ContentSecurityPolicy = HtmlContentSecurityPolicy;
        }

        headers.ContentDisposition = Disposition("inline", file.FileName);
        return Results.File(file.Content, file.ContentType);
    }

    /// <summary>中身の種類の、型の部分(例:「text/html; charset=utf-8」の「text/html」)。読めなければ null。</summary>
    private static string? MediaTypeOf(string contentType) =>
        MediaTypeHeaderValue.TryParse(contentType, out var parsed) && parsed.MediaType.HasValue
            ? parsed.MediaType.Value
            : null;

    private static string Disposition(string type, string fileName) =>
        new ContentDispositionHeaderValue(type) { FileNameStar = fileName }.ToString();
}
