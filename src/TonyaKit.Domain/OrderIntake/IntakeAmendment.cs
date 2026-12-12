using System.Globalization;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.OrderIntake;

/// <summary>人が直した所の種類。</summary>
public enum IntakeAmendmentKind
{
    /// <summary>得意先。</summary>
    Customer = 1,

    /// <summary>注文書の日付。</summary>
    DocumentDate = 2,

    /// <summary>希望の納期。</summary>
    RequestedDeliveryDate = 3,

    /// <summary>明細の商品。</summary>
    Product = 4,

    /// <summary>明細の数量(単位を含む。同じバラの数でも、単位が違えば直した所)。</summary>
    Quantity = 5,

    /// <summary>行を足した(下書きに無い明細)。</summary>
    LineAdded = 6,

    /// <summary>行を消した(下書きの行を、確定に入れなかった)。</summary>
    LineRemoved = 7,
}

/// <summary>
/// 人が直した所の1つ(見せた下書きと、確定した中身の差)。あとで、読み取りがどれだけ合っていたかを数えるために残す。
/// LineNumber は、明細の行の番号(下書きの行の番号。足した行は、下書きの最後の行の次から数える)。得意先と日付には無い(null)。
/// Before と After は、画面に出す書き方(例:「P0011 ほうじ茶 2L」「3ケース」「2027/01/05」)。無いときは null。
/// </summary>
public sealed record IntakeAmendment(IntakeAmendmentKind Kind, int? LineNumber, string? Before, string? After);

/// <summary>
/// 確定した中身(直した所を出すために、見せた下書きと比べるもの)。得意先と商品は、そのときのコードと名前つき。
/// </summary>
public sealed record IntakeConfirmedOrder(
    IntakeCustomer Customer,
    DateOnly DocumentDate,
    DateOnly? RequestedDeliveryDate,
    IReadOnlyList<IntakeConfirmedLine> Lines);

/// <summary>
/// 確定した明細の1行。DraftLineNumber は、下書きのどの行から来たか(手で足した行は null)。
/// 数量は、Unit で数えた数(バラかケース)。
/// </summary>
public sealed record IntakeConfirmedLine(int? DraftLineNumber, IntakeProduct Product, int Quantity, QuantityUnit Unit);

/// <summary>人が直した所を、見せた下書きと確定した中身の差として出す。</summary>
public static class IntakeAmendments
{
    /// <summary>
    /// 見せた下書きと、確定した中身の差を、次の順で並べる:得意先・注文書の日付・希望の納期 →
    /// 下書きの行ごと(行の順。消した行か、商品・数量の順)→ 足した行(確定した中身の順)。何も直していなければ、空の並び。
    /// 確定した明細が、下書きに無い行を指すか、同じ行を2回指していれば、失敗を返す。
    /// </summary>
    public static Result<IReadOnlyList<IntakeAmendment>> Between(IntakeDraft shown, IntakeConfirmedOrder confirmed)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(confirmed);

        var referenced = shown.CheckLineReferences(confirmed.Lines.Select(line => line.DraftLineNumber));
        if (referenced.IsFailure)
        {
            return referenced.Error;
        }

        var amendments = new List<IntakeAmendment>();
        if (shown.Customer?.Id != confirmed.Customer.Id)
        {
            amendments.Add(new(
                IntakeAmendmentKind.Customer, null, TextOf(shown.Customer), TextOf(confirmed.Customer)));
        }

        if (shown.DocumentDate != confirmed.DocumentDate)
        {
            amendments.Add(new(
                IntakeAmendmentKind.DocumentDate, null, TextOf(shown.DocumentDate), TextOf(confirmed.DocumentDate)));
        }

        if (shown.RequestedDeliveryDate != confirmed.RequestedDeliveryDate)
        {
            amendments.Add(new(
                IntakeAmendmentKind.RequestedDeliveryDate,
                null,
                TextOf(shown.RequestedDeliveryDate),
                TextOf(confirmed.RequestedDeliveryDate)));
        }

        var kept = confirmed.Lines
            .Where(line => line.DraftLineNumber is not null)
            .ToDictionary(line => line.DraftLineNumber!.Value);
        foreach (var line in shown.Lines)
        {
            if (!kept.TryGetValue(line.LineNumber, out var confirmedLine))
            {
                amendments.Add(new(
                    IntakeAmendmentKind.LineRemoved, line.LineNumber, JoinTexts(line.WrittenName, TextOf(line.Quantity, line.Unit)), null));
                continue;
            }

            if (line.Product?.Id != confirmedLine.Product.Id)
            {
                amendments.Add(new(
                    IntakeAmendmentKind.Product, line.LineNumber, TextOf(line.Product), TextOf(confirmedLine.Product)));
            }

            if (line.Quantity != confirmedLine.Quantity || line.Unit != confirmedLine.Unit)
            {
                amendments.Add(new(
                    IntakeAmendmentKind.Quantity,
                    line.LineNumber,
                    TextOf(line.Quantity, line.Unit),
                    TextOf(confirmedLine.Quantity, confirmedLine.Unit)));
            }
        }

        // 足した行は、下書きの最後の行の次から数える(下書きの行の番号と、重ならないように)
        var addedLineNumber = shown.Lines.Count == 0 ? 0 : shown.Lines.Max(line => line.LineNumber);
        foreach (var added in confirmed.Lines.Where(line => line.DraftLineNumber is null))
        {
            addedLineNumber++;
            amendments.Add(new(
                IntakeAmendmentKind.LineAdded,
                addedLineNumber,
                null,
                JoinTexts(TextOf(added.Product), TextOf(added.Quantity, added.Unit))));
        }

        return amendments;
    }

    private static string? TextOf(IntakeCustomer? customer) =>
        customer is null ? null : $"{customer.Code} {customer.Name}";

    private static string? TextOf(IntakeProduct? product) =>
        product is null ? null : $"{product.Code} {product.Name}";

    // 画面の日付の書き方(DisplayFormat.Date)と同じ形
    private static string TextOf(DateOnly date) =>
        date.ToString("yyyy'/'MM'/'dd", CultureInfo.InvariantCulture);

    private static string? TextOf(DateOnly? date) => date is { } value ? TextOf(value) : null;

    private static string? TextOf(int? quantity, QuantityUnit unit) =>
        quantity is { } value
            ? value.ToString(CultureInfo.InvariantCulture) + (unit == QuantityUnit.Case ? "ケース" : "バラ")
            : null;

    private static string? JoinTexts(params string?[] texts)
    {
        var present = texts.Where(text => !string.IsNullOrEmpty(text)).ToList();
        return present.Count == 0 ? null : string.Join(" ", present);
    }
}
