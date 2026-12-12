using System.Security.Cryptography;
using System.Text;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.OrderIntake;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 見本の読み取り役(docs/05-architecture.md の10。期1-4)。鍵なしで動き、取り込んだファイルの SHA-256 で見本を見分けて、
/// 見本ごとの答え(SampleData/OrderDocuments の *.answer.json。アプリに埋め込む)を返す。知らないファイルは「読めませんでした」。
/// 見本の PDF と PNG は手順7で作り、そのときに答えのハッシュも書き換わるので、ここでは答えの中身と、ハッシュでの見分け方を確かめる
/// (埋め込んだ答えのハッシュは、答えに書いてあるものを読んで使う。決まった値に頼らない)。DBは使わない。
/// </summary>
public sealed class SampleOrderDocumentReaderTests
{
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
