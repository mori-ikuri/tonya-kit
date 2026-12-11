using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;

namespace TonyaKit.Office;

/// <summary>
/// 請求書の写し(書類の保存に入れた、発行した時のファイル)を開く口。事務のアプリを使える役の利用者だけが開ける。
/// 開くときに、ファイルの中身のハッシュ値を、保存したときの値と比べる(合わなければ、中身を返さない。1-1の書類の保存の口)。
/// 写しのHTMLの中では、スクリプトも外の読み込みも動かさない(Content-Security-Policy)。値は描き出すときにHTMLの決まりで書き換えてあるが、重ねて守る。
/// 返し方は、保存した書類の版のファイルを開く口(<see cref="StoredDocumentFileEndpoint"/>)と同じ(<see cref="StoredFileResponse"/>)。
/// </summary>
internal static class InvoiceCopyEndpoint
{
    /// <summary>写しを開く道(画面からのリンクに使う。先頭の / は付けない)。</summary>
    public static string PathOf(Guid invoiceId) => $"invoices/{invoiceId}/copy";

    public static IEndpointRouteBuilder MapInvoiceCopy(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/invoices/{id:guid}/copy", OpenAsync).RequireAuthorization();
        return endpoints;
    }

    private static async Task<IResult> OpenAsync(
        Guid id,
        InvoiceService invoices,
        StoredDocumentService documents,
        HttpContext context,
        CancellationToken cancellationToken)
    {
        var invoice = await invoices.FindAsync(id, cancellationToken);
        if (invoice is null)
        {
            return Results.NotFound();
        }

        // 写しは、発行した時の版(版1)を開く
        return StoredFileResponse.Of(await documents.OpenAsync(invoice.CopyDocumentId, 1, cancellationToken), context);
    }
}
