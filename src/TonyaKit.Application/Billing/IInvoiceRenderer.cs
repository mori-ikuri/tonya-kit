using TonyaKit.Domain.Billing;

namespace TonyaKit.Application.Billing;

/// <summary>
/// 請求書の写しの描き出し(差し替えられる口)。発行した請求書から、写しのファイルの中身・名前・種類を返す。
/// いまは、印刷できる見た目のHTML(Infrastructure の HtmlInvoiceRenderer)。
/// PDFにするときは、この口の実装を足して差し替える(請求書の計算・保存・画面は変えない)。
/// 同じ請求書からは、いつも同じ中身を返す(写しの中身のハッシュ値が、描き出した時刻で変わらないように)。
/// </summary>
public interface IInvoiceRenderer
{
    InvoiceCopy Render(Invoice invoice);
}

/// <summary>描き出した写し。ファイル名(例:IV-2701-0001.html)・中身の型(例:text/html; charset=utf-8)・中身。</summary>
public sealed record InvoiceCopy(string FileName, string ContentType, ReadOnlyMemory<byte> Content);
