using System.Text.Json;
using System.Text.Json.Serialization;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.OrderIntake;

namespace TonyaKit.Infrastructure.OrderIntake;

/// <summary>
/// 見本の読み取り役(docs/05-architecture.md の10)。鍵なしで動き、決まった見本の注文書に、決まった答えを返す。
/// 見本は、取り込んだファイルの SHA-256 で見分ける。答えは、SampleData/OrderDocuments の *.answer.json(アプリに埋め込んだもの)。
/// 知らないファイルには、得意先も明細も無く、読めなかった所を1つだけ持つ結果を返す(例外にしない)。
/// 答えは、作るときに渡す(アプリは埋め込みの答えを渡し、テストは自分で作った中身のハッシュの答えを渡せる)。
/// </summary>
internal sealed class SampleOrderDocumentReader : IOrderDocumentReader
{
    /// <summary>読み取り役の名前(取り込みに残し、画面に出す)。</summary>
    public const string ReaderName = "見本の読み取り役";

    /// <summary>知らないファイルの、読めなかった所。</summary>
    public const string UnreadableMessage = "見本の読み取り役では、この書類を読めませんでした。原本を見ながら、手で入力してください。";

    /// <summary>答えの埋め込みの資源の名前の頭と終わり(TonyaKit.Infrastructure.csproj で、この名前にしている)。</summary>
    private const string AnswerResourcePrefix = "SampleData/OrderDocuments/";

    private const string AnswerResourceSuffix = ".answer.json";

    // 答えの JSON は、項目の名前を小文字で始める。種類(単位)は名前で書く。
    // 足りない項目・知らない項目・null にできない所の null は、まちがいとして読まない(答えの書きまちがいを、早く見つける)
    private static readonly JsonSerializerOptions AnswerJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private static readonly OrderDocumentReading Unreadable = new(null, null, null, [], [UnreadableMessage]);

    private readonly Dictionary<string, OrderDocumentReading> _readings = new(StringComparer.Ordinal);

    /// <param name="answers">見本ごとの答え。どのファイル(SHA-256)も、1つの答えにだけ入れる。</param>
    public SampleOrderDocumentReader(IEnumerable<SampleOrderDocumentAnswer> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);

        foreach (var answer in answers)
        {
            var reading = answer.ToReading();
            foreach (var file in answer.Files)
            {
                if (!StoredDocumentVersion.IsSha256Hex(file.Sha256))
                {
                    throw new ArgumentException(
                        $"見本の答えの SHA-256 は、16進の小文字64文字で書いてください({file.Name})。", nameof(answers));
                }

                if (!_readings.TryAdd(file.Sha256, reading))
                {
                    throw new ArgumentException($"同じ SHA-256 の見本が、2つ以上あります({file.Name})。", nameof(answers));
                }
            }
        }
    }

    public string Name => ReaderName;

    public Task<OrderDocumentReading> ReadAsync(OrderDocumentFile file, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(file);

        return Task.FromResult(_readings.GetValueOrDefault(file.Sha256) ?? Unreadable);
    }

    /// <summary>アプリに埋め込んだ答え(SampleData/OrderDocuments/*.answer.json)を、名前の順に読む。</summary>
    public static IReadOnlyList<SampleOrderDocumentAnswer> LoadEmbeddedAnswers()
    {
        var assembly = typeof(SampleOrderDocumentReader).Assembly;
        var answers = new List<SampleOrderDocumentAnswer>();
        var names = assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(AnswerResourcePrefix, StringComparison.Ordinal)
                && name.EndsWith(AnswerResourceSuffix, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        foreach (var name in names)
        {
            using var stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"見本の答えを読めません({name})。");
            answers.Add(JsonSerializer.Deserialize<SampleOrderDocumentAnswer>(stream, AnswerJsonOptions)
                ?? throw new InvalidOperationException($"見本の答えが空です({name})。"));
        }

        return answers;
    }
}

/// <summary>
/// 見本の注文書の答え(*.answer.json の中身)。Files は、この答えを返す見本のファイル(PDF と、同じ中身の画像)と、その SHA-256。
/// ほかの項目は、読み取りの結果(<see cref="OrderDocumentReading"/>)と同じ。
/// </summary>
internal sealed record SampleOrderDocumentAnswer(
    string Description,
    IReadOnlyList<SampleOrderDocumentFile> Files,
    DateOnly? DocumentDate,
    DateOnly? RequestedDeliveryDate,
    OrderDocumentReadingCustomer? Customer,
    IReadOnlyList<OrderDocumentReadingLine> Lines,
    IReadOnlyList<string> UnreadableParts)
{
    public OrderDocumentReading ToReading() =>
        new(DocumentDate, RequestedDeliveryDate, Customer, Lines, UnreadableParts);
}

/// <summary>見本のファイルの名前と、中身の SHA-256(16進の小文字64文字)。</summary>
internal sealed record SampleOrderDocumentFile(string Name, string Sha256);
