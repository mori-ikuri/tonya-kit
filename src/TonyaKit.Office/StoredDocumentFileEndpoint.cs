using TonyaKit.Application.Documents;

namespace TonyaKit.Office;

/// <summary>
/// 保存した書類の、ある版のファイルを開く口。事務のアプリを使える役の利用者だけが開ける(請求書の写しを開く口と同じ)。
/// 開くたびに、ファイルの中身のハッシュ値を、保存したときの値と比べる(合わなければ、中身を返さない)。
/// 返し方(中身の種類・CSP・ファイル名)は、<see cref="StoredFileResponse"/> に書いてある。
/// </summary>
internal static class StoredDocumentFileEndpoint
{
    /// <summary>版のファイルを開く道(画面からのリンクに使う。先頭の / は付けない)。</summary>
    public static string PathOf(Guid documentId, int version) => $"documents/{documentId}/versions/{version}/file";

    public static IEndpointRouteBuilder MapStoredDocumentFile(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/documents/{id:guid}/versions/{version:int}/file", OpenAsync).RequireAuthorization();
        return endpoints;
    }

    private static async Task<IResult> OpenAsync(
        Guid id,
        int version,
        StoredDocumentService documents,
        HttpContext context,
        CancellationToken cancellationToken) =>
        StoredFileResponse.Of(await documents.OpenAsync(id, version, cancellationToken), context);
}
