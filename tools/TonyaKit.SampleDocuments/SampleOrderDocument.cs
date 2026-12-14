namespace TonyaKit.SampleDocuments;

/// <summary>
/// 見本の注文書(得意先Aの注文書。2027年1月4日付)の中身と、置き場所。
/// 中身は、得意先の書き方(呼び名)で書いた注文書。会社・店・住所・電話・品名は、すべて架空(docs/02-company.md の見本データの決まり)。
/// 見本の読み取り役の答え(*.answer.json)は、この中身に合わせてある。中身を変えたら、答えの中身も直す。
/// </summary>
internal static class SampleOrderDocument
{
    /// <summary>置き場所(リポジトリのいちばん上からの場所)。見本の読み取り役の答えと同じ所。</summary>
    public static readonly string RelativeDirectory = Path.Combine("src", "TonyaKit.Infrastructure", "SampleData", "OrderDocuments");

    public const string PdfFileName = "order-customer-a-2027-01-04.pdf";

    public const string PngFileName = "order-customer-a-2027-01-04.png";

    /// <summary>見本の読み取り役の答え。files に、上の2つのファイルの名前と SHA-256 がある。</summary>
    public const string AnswerFileName = "order-customer-a-2027-01-04.answer.json";

    /// <summary>
    /// 注文書の HTML。字体は、渡された字体のファイル(Noto Sans JP の Regular)を data: URL にして @font-face で読み込み、
    /// font-family はそれだけにする(ほかの字体に落ちないよう、使う字は、その字体にあるものだけ。絵文字や特殊な記号は使わない)。
    /// 太字と斜体は使わない(ブラウザが太字や斜体を作ることも止める)。値段は書かない。
    /// 紙は A4(210mm × 297mm)で、余白は紙の中(body の内側の余白)に取る。PDF と、画面の写し(PNG)が、同じ見た目になるようにするため。
    /// </summary>
    public static string Html(byte[] font) => $$"""
        <!DOCTYPE html>
        <html lang="ja">
        <head>
        <meta charset="utf-8">
        <title>注文書 みなも東町ストア 2027-01-04</title>
        <style>
        @font-face {
          font-family: "SampleDocumentFont";
          src: url("data:font/otf;base64,{{Convert.ToBase64String(font)}}") format("opentype");
          font-weight: 400;
          font-style: normal;
        }

        @page {
          size: 210mm 297mm;
          margin: 0;
        }

        * {
          box-sizing: border-box;
          margin: 0;
          padding: 0;
        }

        html {
          font-family: "SampleDocumentFont";
          font-size: 11pt;
          font-weight: 400;
          font-style: normal;
          font-synthesis: none;
          line-height: 1.6;
          color: #000;
          background: #fff;
        }

        body {
          padding: 20mm 22mm;
        }

        h1 {
          font-size: 22pt;
          font-weight: 400;
          text-align: center;
          padding-bottom: 2mm;
          border-bottom: 0.4mm solid #000;
        }

        .date {
          margin-top: 6mm;
          text-align: right;
        }

        .to {
          margin-top: 4mm;
          width: 90mm;
          font-size: 14pt;
          border-bottom: 0.3mm solid #000;
        }

        .from {
          margin-top: 6mm;
          margin-left: 96mm;
        }

        .from-name {
          font-size: 13pt;
        }

        .delivery {
          margin-top: 10mm;
        }

        .label {
          margin-right: 6mm;
        }

        table {
          margin-top: 4mm;
          width: 100%;
          border-collapse: collapse;
        }

        th,
        td {
          font-weight: 400;
          border: 0.3mm solid #000;
          padding: 2mm 3mm;
        }

        th {
          text-align: center;
        }

        .no {
          width: 14mm;
          text-align: center;
        }

        .quantity {
          width: 34mm;
          text-align: right;
        }

        th.quantity {
          text-align: center;
        }

        .remarks {
          margin-top: 10mm;
        }

        .remarks-text {
          margin-top: 1mm;
          padding: 3mm;
          border: 0.3mm solid #000;
        }
        </style>
        </head>
        <body>
        <h1>注文書</h1>
        <p class="date">2027年1月4日</p>
        <p class="to">株式会社みなも商会 御中</p>
        <div class="from">
          <p class="from-name">みなも東町ストア</p>
          <p>〒000-0000</p>
          <p>架空県みなも市東町1-1</p>
          <p>電話 000-0000-0000</p>
        </div>
        <p class="delivery"><span class="label">納品希望日</span>2027年1月5日</p>
        <table>
          <thead>
            <tr><th class="no">No</th><th>品名</th><th class="quantity">数量</th></tr>
          </thead>
          <tbody>
            <tr><td class="no">1</td><td>お茶 500ペット</td><td class="quantity">2ケース</td></tr>
            <tr><td class="no">2</td><td>麦茶 2リットル</td><td class="quantity">3ケース</td></tr>
            <tr><td class="no">3</td><td>缶ビール 350</td><td class="quantity">1ケース</td></tr>
          </tbody>
        </table>
        <div class="remarks">
          <p>備考</p>
          <p class="remarks-text">いつもありがとうございます。よろしくお願いいたします。</p>
        </div>
        </body>
        </html>
        """;
}
