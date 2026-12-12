using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.OrderIntake;

/// <summary>
/// 読み取りの結果:読み取り役が、注文書から読んだもの。書いてあるまま(得意先の書き方)と、読み取り役の候補(コード)を持つ。
/// 読めなかった所は、人が原本を見て直すための文の並び。読み取り役は確定しない(下書きの材料を返すだけ)。
/// 取り込みに、そのまま残す(あとで、読み取りがどれだけ合っていたかを数えるため。docs/03-business.md の6)。
/// 下書きを作る決まり(<see cref="IntakeDraft.Build"/>)が、この形を受け取るので、Domain に置く。
/// </summary>
/// <param name="DocumentDate">注文書の日付。読めなければ null。</param>
/// <param name="RequestedDeliveryDate">希望の納期。書いていないか、読めなければ null。</param>
/// <param name="Customer">得意先。読めなければ null。</param>
/// <param name="Lines">明細(書いてある順)。</param>
/// <param name="UnreadableParts">読めなかった所(人に見せる文)。</param>
public sealed record OrderDocumentReading(
    DateOnly? DocumentDate,
    DateOnly? RequestedDeliveryDate,
    OrderDocumentReadingCustomer? Customer,
    IReadOnlyList<OrderDocumentReadingLine> Lines,
    IReadOnlyList<string> UnreadableParts);

/// <summary>読んだ得意先。WrittenName は書いてある名前、CustomerCode は読み取り役の候補(得意先のコード。分からなければ null)。</summary>
public sealed record OrderDocumentReadingCustomer(string WrittenName, string? CustomerCode);

/// <summary>
/// 読んだ明細の1行。WrittenName は書いてある品名(得意先の書き方)。Quantity は、Unit で数えた数量(読めなければ null)。
/// ProductCode は、読み取り役の商品の候補(商品のコード。分からなければ null)。
/// </summary>
public sealed record OrderDocumentReadingLine(string WrittenName, int? Quantity, QuantityUnit Unit, string? ProductCode);
