using System.Globalization;
using System.Net;
using System.Text;
using TonyaKit.Application.Billing;
using TonyaKit.Domain;
using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Infrastructure.Billing;

/// <summary>
/// 請求書の写しを、印刷できる見た目のHTMLに描き出す(<see cref="IInvoiceRenderer"/> の、いまの実装)。
/// HTMLは1つのファイルで完結させ、外の字体・画像・スクリプトを読まない(字体は、見る人の端末のものを使う)。
/// 請求書の値は、どれもHTMLの決まりで書き換えてから入れる(宛名などに &lt; が入っていても、タグにならない)。
/// 載せるもの(docs/03 の6つ):発行する会社の名前と登録番号・取引の年月日(返品は、返品の日と元の売上の日)・
/// 取引の内容(軽減税率の対象に ※)・税率ごとの合計と税率・税率ごとの消費税額・受け取る会社の名前。
/// 出し直した請求書には、どの請求書を取り消して出し直したものかも載せる(1-4)。
/// 日付と金額の書き方は、画面(Web.Shared の DisplayFormat)と同じにする。
/// </summary>
internal sealed class HtmlInvoiceRenderer : IInvoiceRenderer
{
    public const string ContentType = "text/html; charset=utf-8";

    // 改行は、どの環境でも同じ中身(同じハッシュ値)になるように、\n にそろえる
    private static readonly string Style = """
        body { margin: 24px; color: #000; background: #fff; font-family: sans-serif; font-size: 14px; line-height: 1.5; }
        .invoice { max-width: 900px; margin: 0 auto; }
        h1 { margin: 0 0 24px; text-align: center; font-size: 28px; letter-spacing: 0.5em; }
        .heading { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 24px; margin-bottom: 16px; }
        .recipient p, .issuer { margin: 0; }
        .customer { margin-bottom: 4px; padding-bottom: 2px; border-bottom: 1px solid #000; font-size: 20px; }
        table { border-collapse: collapse; }
        .facts th { padding: 1px 12px 1px 0; font-weight: normal; text-align: left; }
        .facts td { padding: 1px 0; }
        .issuer { margin-top: 8px; }
        .total { display: inline-block; margin: 8px 0 16px; padding-bottom: 2px; border-bottom: 2px solid #000; font-size: 18px; }
        .lines { width: 100%; margin-bottom: 16px; }
        .taxes { min-width: 50%; margin-bottom: 16px; }
        .lines th, .lines td, .taxes th, .taxes td { padding: 4px 6px; border: 1px solid #000; }
        .lines th, .taxes th { background: #eee; font-weight: normal; }
        .number { text-align: right; white-space: nowrap; }
        .note { margin: 2px 0; font-size: 12px; }
        small { font-size: 12px; }
        @media print { body { margin: 0; } }

        """.ReplaceLineEndings("\n");

    public InvoiceCopy Render(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);

        var html = new StringBuilder();
        html.Append("<!DOCTYPE html>\n<html lang=\"ja\">\n<head>\n<meta charset=\"utf-8\">\n")
            .Append("<title>").Append(Encode($"請求書 {invoice.Number}")).Append("</title>\n")
            .Append("<style>\n").Append(Style).Append("</style>\n")
            .Append("</head>\n<body>\n<article class=\"invoice\">\n<h1>請求書</h1>\n");
        AppendHeading(html, invoice);
        if (invoice.ReplacesInvoiceNumber is { } replacedNumber)
        {
            // 出し直した請求書には、どの請求書を取り消して出し直したものかを載せる(前の請求書と取り違えないように)
            html.Append("<p>").Append(Encode($"この請求書は、{replacedNumber} を取り消して出し直したものです。")).Append("</p>\n");
        }

        html.Append("<p class=\"total\">ご請求金額 <strong>").Append(Encode(Yen(invoice.TotalAmount))).Append("</strong>(税込)</p>\n");
        AppendLines(html, invoice);
        AppendTaxes(html, invoice);
        AppendNotes(html, invoice);
        html.Append("</article>\n</body>\n</html>\n");

        return new InvoiceCopy($"{invoice.Number}.html", ContentType, Encoding.UTF8.GetBytes(html.ToString()));
    }

    /// <summary>宛名(左)と、番号・日付・発行する会社(右)。</summary>
    private static void AppendHeading(StringBuilder html, Invoice invoice)
    {
        html.Append("<div class=\"heading\">\n<div class=\"recipient\">\n")
            .Append("<p class=\"customer\">").Append(Encode($"{invoice.CustomerName} 御中")).Append("</p>\n");
        if (invoice.BillingAddress is { } billingAddress)
        {
            html.Append("<p>").Append(Encode(billingAddress)).Append("</p>\n");
        }

        html.Append("</div>\n<div>\n<table class=\"facts\">\n");
        AppendFact(html, "番号", invoice.Number);
        AppendFact(html, "請求日", Date(invoice.IssueDate));
        if (invoice.ClosingDate is { } closingDate && invoice.PeriodStart is { } periodStart)
        {
            AppendFact(html, "締めの日", Date(closingDate));
            AppendFact(html, "期間", $"{Date(periodStart)}〜{Date(closingDate)}");
        }

        AppendFact(html, "お支払いの期日", Date(invoice.DueDate));
        html.Append("</table>\n<p class=\"issuer\">").Append(Encode(invoice.IssuerName));
        if (invoice.IssuerAddress is { } issuerAddress)
        {
            html.Append("<br>").Append(Encode(issuerAddress));
        }

        if (invoice.IssuerPhone is { } issuerPhone)
        {
            html.Append("<br>").Append(Encode($"電話 {issuerPhone}"));
        }

        html.Append("<br>").Append(Encode($"登録番号 {invoice.RegistrationNumber}")).Append("</p>\n</div>\n</div>\n");
    }

    private static void AppendFact(StringBuilder html, string name, string value) =>
        html.Append("<tr><th>").Append(Encode(name)).Append("</th><td>").Append(Encode(value)).Append("</td></tr>\n");

    /// <summary>売上の行。返品・赤・黒は、元の売上の日と番号も出す。</summary>
    private static void AppendLines(StringBuilder html, Invoice invoice)
    {
        html.Append("<table class=\"lines\">\n<thead>\n<tr>")
            .Append("<th>日付</th><th>伝票</th><th>内容</th><th>数量</th><th>単価</th><th>金額(税抜)</th><th>税率</th>")
            .Append("</tr>\n</thead>\n<tbody>\n");
        foreach (var line in invoice.Lines)
        {
            html.Append("<tr><td>").Append(Encode(Date(line.SalesDate))).Append("</td><td>")
                .Append(Encode($"{KindName(line.SaleKind)} {line.SaleNumber}"));
            if (line.OriginalSaleNumber is { } originalNumber && line.OriginalSalesDate is { } originalDate)
            {
                html.Append("<br><small>").Append(Encode($"元の売上 {Date(originalDate)} {originalNumber}")).Append("</small>");
            }

            html.Append("</td><td>").Append(Encode($"{line.ProductCode} {line.ProductName}{(line.IsReducedRate ? " ※" : string.Empty)}"))
                .Append("</td>");
            AppendNumber(html, line.Quantity.ToString(CultureInfo.InvariantCulture));
            AppendNumber(html, UnitPrice(line.UnitPrice));
            AppendNumber(html, Yen(line.Amount));
            AppendNumber(html, Percent(line.TaxPercent));
            html.Append("</tr>\n");
        }

        html.Append("</tbody>\n</table>\n");
    }

    /// <summary>税率ごとの合計(差し引きの額)と消費税額。</summary>
    private static void AppendTaxes(StringBuilder html, Invoice invoice)
    {
        html.Append("<table class=\"taxes\">\n<thead>\n<tr><th>税率</th><th>税率ごとの合計(税抜)</th><th>消費税額</th></tr>\n</thead>\n<tbody>\n");
        foreach (var summary in invoice.TaxSummaries)
        {
            var rate = summary.TaxCategory == TaxCategory.Reduced
                ? $"{Percent(summary.TaxPercent)}(軽減税率)"
                : Percent(summary.TaxPercent);
            html.Append("<tr><td>").Append(Encode(rate)).Append("</td>");
            AppendNumber(html, Yen(summary.TaxableAmount));
            AppendNumber(html, Yen(summary.TaxAmount));
            html.Append("</tr>\n");
        }

        html.Append("</tbody>\n<tfoot>\n<tr><th>合計</th>");
        AppendNumber(html, Yen(invoice.TaxableAmount));
        AppendNumber(html, Yen(invoice.TaxAmount));
        html.Append("</tr>\n</tfoot>\n</table>\n");
    }

    private static void AppendNotes(StringBuilder html, Invoice invoice)
    {
        var reducedPercents = invoice.Lines
            .Where(line => line.IsReducedRate)
            .Select(line => line.TaxPercent)
            .Distinct()
            .Order()
            .Select(Percent)
            .ToList();
        if (reducedPercents.Count > 0)
        {
            AppendNote(html, $"※は軽減税率({string.Join("・", reducedPercents)})の対象です。");
        }

        if (invoice.Lines.Any(line => line.Amount < 0m))
        {
            AppendNote(html, "返品と赤(取り消し)の行は、マイナスの金額です。税率ごとの合計は、それを差し引いた額です。");
        }

        AppendNote(html, $"消費税額は、税率ごとの合計に1回だけかけて、端数を{RoundingName(invoice.RoundingMode)}ています。");
    }

    private static void AppendNote(StringBuilder html, string text) =>
        html.Append("<p class=\"note\">").Append(Encode(text)).Append("</p>\n");

    private static void AppendNumber(StringBuilder html, string value) =>
        html.Append("<td class=\"number\">").Append(Encode(value)).Append("</td>");

    private static string Encode(string value) => WebUtility.HtmlEncode(value);

    private static string KindName(SaleKind kind) => kind switch
    {
        SaleKind.Shipment => "売上",
        SaleKind.Return => "返品",
        SaleKind.Reversal => "赤(取り消し)",
        SaleKind.Correction => "黒(正しい伝票)",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "売上の種類が、決めたもののどれでもありません。"),
    };

    private static string RoundingName(RoundingMode mode) => mode switch
    {
        RoundingMode.Floor => "切り捨て",
        RoundingMode.HalfUp => "四捨五入し",
        RoundingMode.Ceiling => "切り上げ",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "端数処理が、決めたもののどれでもありません。"),
    };

    private static string Date(DateOnly date) => date.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);

    private static string Yen(decimal amount) => amount.ToString("#,0", CultureInfo.InvariantCulture) + "円";

    private static string UnitPrice(decimal unitPrice) => unitPrice.ToString("#,0.##", CultureInfo.InvariantCulture) + "円";

    private static string Percent(decimal percent) => percent.ToString("0.##", CultureInfo.InvariantCulture) + "%";
}
