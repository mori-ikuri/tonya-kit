using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.OrderIntake;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 見本の読み取り役(docs/05-architecture.md の10。期1-4)。鍵なしで動き、取り込んだファイルの SHA-256 で見本を見分けて、
/// 見本ごとの答え(SampleData/OrderDocuments の *.answer.json。アプリに埋め込む)を返す。知らないファイルは「読めませんでした」。
/// 見本の注文書(同じ置き場所の PDF と PNG。作る道具は tools/TonyaKit.SampleDocuments)は、リポジトリのファイルを読んで、
/// 答えのハッシュと合うこと・読み取り役が両方を見分けること・埋め込まれた字体を確かめる(作り直して、答えのハッシュを直し忘れると落ちる)。
/// ハッシュは、決まった値をテストに書かず、答えに書いてあるものを読んで使う(作り直すたびに変わるため)。DBは使わない。
/// </summary>
public sealed partial class SampleOrderDocumentReaderTests
{
    /// <summary>見本の注文書の PDF と PNG の名前(答えの files と同じ)。</summary>
    private const string PdfFileName = "order-customer-a-2027-01-04.pdf";

    private const string PngFileName = "order-customer-a-2027-01-04.png";

    [Fact(DisplayName = "アプリに埋め込んだ見本の答えは、得意先Aの 1/4 付の注文書(PDF と PNG)。8%の商品2つと10%の商品1つで、2行目の候補は、わざと P0011(正しくは P0002)")]
    public void Embedded_answer_is_the_order_of_customer_a()
    {
        var answer = Assert.Single(SampleOrderDocumentReader.LoadEmbeddedAnswers());

        Assert.Equal(
            ["order-customer-a-2027-01-04.pdf", "order-customer-a-2027-01-04.png"],
            answer.Files.Select(file => file.Name));
        Assert.All(answer.Files, file => Assert.True(StoredDocumentVersion.IsSha256Hex(file.Sha256), file.Name));
        Assert.Equal(ExpectedReading, answer.ToReading(), ReadingComparer.Instance);
    }

    [Fact(DisplayName = "見本の読み取り役は、答えに書いた SHA-256 のファイルに、その答えを返す(PDF にも、同じ中身の PNG にも、同じ答え)")]
    public async Task Known_files_get_their_answer()
    {
        var answer = Assert.Single(SampleOrderDocumentReader.LoadEmbeddedAnswers());
        var reader = new SampleOrderDocumentReader([answer]);

        foreach (var file in answer.Files)
        {
            var reading = await reader.ReadAsync(new OrderDocumentFile(file.Name, DocumentContentType.Pdf, [], file.Sha256));

            Assert.Equal(ExpectedReading, reading, ReadingComparer.Instance);
        }
    }

    [Fact(DisplayName = "知らないファイル(答えに無いハッシュ)には、得意先も明細も無く、読めなかった所を1つだけ持つ結果を返す(例外にしない)")]
    public async Task Unknown_file_is_unreadable()
    {
        var reader = new SampleOrderDocumentReader(SampleOrderDocumentReader.LoadEmbeddedAnswers());
        var content = Encoding.UTF8.GetBytes("%PDF-1.7\n見本ではない注文書");

        var reading = await reader.ReadAsync(
            new OrderDocumentFile("other.pdf", DocumentContentType.Pdf, content, Convert.ToHexStringLower(SHA256.HashData(content))));

        Assert.Equal(
            new OrderDocumentReading(
                null, null, null, [], ["見本の読み取り役では、この書類を読めませんでした。原本を見ながら、手で入力してください。"]),
            reading,
            ReadingComparer.Instance);
        Assert.Equal("見本の読み取り役", reader.Name);
    }

    [Fact(DisplayName = "答えのハッシュが SHA-256 の16進(小文字64文字)でないか、同じハッシュが2つ以上あれば、読み取り役を作るときに断る(答えの書きまちがいを早く見つける)")]
    public void Invalid_answers_are_rejected()
    {
        var answer = Assert.Single(SampleOrderDocumentReader.LoadEmbeddedAnswers());
        var hash = new string('a', StoredDocumentVersion.Sha256Length);

        Assert.Throws<ArgumentException>(() => new SampleOrderDocumentReader(
            [answer with { Files = [new SampleOrderDocumentFile("upper.pdf", hash.ToUpperInvariant())] }]));
        Assert.Throws<ArgumentException>(() => new SampleOrderDocumentReader(
            [answer with { Files = [new SampleOrderDocumentFile("short.pdf", hash[1..])] }]));
        Assert.Throws<ArgumentException>(() => new SampleOrderDocumentReader(
            [answer with { Files = [new SampleOrderDocumentFile("a.pdf", hash), new SampleOrderDocumentFile("a.png", hash)] }]));
        Assert.Throws<ArgumentException>(() => new SampleOrderDocumentReader(
            [
                answer with { Files = [new SampleOrderDocumentFile("a.pdf", hash)] },
                answer with { Files = [new SampleOrderDocumentFile("b.pdf", hash)] },
            ]));
    }

    [Fact(DisplayName = "アプリの既定の読み取り役は、見本の読み取り役で、埋め込んだ答えを使う")]
    public async Task App_uses_the_sample_reader_by_default()
    {
        await using var app = new TestApp();
        var reader = app.Get<IOrderDocumentReader>();
        var file = Assert.Single(SampleOrderDocumentReader.LoadEmbeddedAnswers()).Files[0];

        var reading = await reader.ReadAsync(new OrderDocumentFile(file.Name, DocumentContentType.Pdf, [], file.Sha256));

        Assert.IsType<SampleOrderDocumentReader>(reader);
        Assert.Equal("見本の読み取り役", reader.Name);
        Assert.Equal(ExpectedReading, reading, ReadingComparer.Instance);
    }

    [Fact(DisplayName = "リポジトリの見本の注文書(PDF と PNG)の SHA-256 は、アプリに埋め込んだ答えの files と合う(作り直して、答えのハッシュを直し忘れると落ちる)")]
    public async Task Repository_files_match_the_answer_hashes()
    {
        var answer = Assert.Single(SampleOrderDocumentReader.LoadEmbeddedAnswers());

        foreach (var file in answer.Files)
        {
            var actual = Sha256Hex(await File.ReadAllBytesAsync(SampleFilePath(file.Name)));

            Assert.True(
                actual == file.Sha256,
                $"{file.Name} の SHA-256 が、答えと違います(答え:{file.Sha256}。ファイル:{actual})。" +
                "見本を作り直したら、答えのハッシュも直します(SampleData/OrderDocuments/README.md)。");
        }
    }

    [Fact(DisplayName = "アプリの既定の読み取り役は、リポジトリの見本の PDF と PNG の両方を見分けて、同じ答え(得意先A・明細3行・2行目の候補は P0011)を返す。どちらも、取り込みが受け取る形(中身の頭のバイトで PDF と PNG)")]
    public async Task App_reader_reads_repository_pdf_and_png()
    {
        await using var app = new TestApp();
        var reader = app.Get<IOrderDocumentReader>();

        foreach (var (name, contentType) in new[] { (PdfFileName, DocumentContentType.Pdf), (PngFileName, DocumentContentType.Png) })
        {
            var content = await File.ReadAllBytesAsync(SampleFilePath(name));
            Assert.Equal(contentType, DocumentContentType.Detect(content));

            var reading = await reader.ReadAsync(new OrderDocumentFile(name, contentType, content, Sha256Hex(content)));

            Assert.Equal(ExpectedReading, reading, ReadingComparer.Instance);
        }
    }

    [Fact(DisplayName = "リポジトリの見本の PDF に埋め込まれた字体は、Noto Sans JP の Regular(NotoSansJP-Regular の部分集合)だけ")]
    public async Task Repository_pdf_embeds_only_noto_sans_jp()
    {
        // 字体の辞書は、圧縮せずに書かれている(Chrome の PDF の部品の書き方)ので、字体の名前を中身から拾える。
        // 名前を1つも拾えなくなったら(字体の辞書を圧縮する作り方に変わったら)、pdffonts で確かめて、このテストを直す
        var pdf = Encoding.Latin1.GetString(await File.ReadAllBytesAsync(SampleFilePath(PdfFileName)));
        var fontNames = FontName().Matches(pdf).Select(match => match.Groups["name"].Value).Distinct().ToList();

        Assert.NotEmpty(fontNames);
        Assert.All(fontNames, name => Assert.Matches("^[A-Z]{6}\\+NotoSansJP-Regular$", name));
    }

    /// <summary>リポジトリの中の、見本の注文書の場所。テストの出力先から上へたどって、リポジトリのいちばん上を探す。</summary>
    private static string SampleFilePath(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "TonyaKit.slnx")))
        {
            directory = directory.Parent;
        }

        var root = directory?.FullName ?? throw new InvalidOperationException("リポジトリのいちばん上が見つかりません。");
        return Path.Combine(root, "src", "TonyaKit.Infrastructure", "SampleData", "OrderDocuments", name);
    }

    private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>PDF の字体の名前(字体の辞書の BaseFont と、字体の説明の FontName)。</summary>
    [GeneratedRegex(@"/(?:BaseFont|FontName)\s*/(?<name>[^\s/<>\[\]()]+)")]
    private static partial Regex FontName();

    /// <summary>見本の注文書の答え(docs/phase-1.md 1-4 の決定と、設計の書き付けの形)。</summary>
    private static OrderDocumentReading ExpectedReading => new(
        new DateOnly(2027, 1, 4),
        new DateOnly(2027, 1, 5),
        new OrderDocumentReadingCustomer("みなも東町ストア", "C0001"),
        [
            new OrderDocumentReadingLine("お茶 500ペット", 2, QuantityUnit.Case, "P0001"),
            new OrderDocumentReadingLine("麦茶 2リットル", 3, QuantityUnit.Case, "P0011"),
            new OrderDocumentReadingLine("缶ビール 350", 1, QuantityUnit.Case, "P0023"),
        ],
        []);

    /// <summary>読み取りの結果を、中身(並びの中身を含む)で比べる(record の並びは、中身では比べられないため)。</summary>
    private sealed class ReadingComparer : IEqualityComparer<OrderDocumentReading>
    {
        public static readonly ReadingComparer Instance = new();

        public bool Equals(OrderDocumentReading? x, OrderDocumentReading? y) =>
            x is not null && y is not null
            && x.DocumentDate == y.DocumentDate
            && x.RequestedDeliveryDate == y.RequestedDeliveryDate
            && x.Customer == y.Customer
            && x.Lines.SequenceEqual(y.Lines)
            && x.UnreadableParts.SequenceEqual(y.UnreadableParts);

        public int GetHashCode(OrderDocumentReading obj) => obj.Lines.Count;
    }
}
