using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.OrderIntake;

/// <summary>
/// 人が直した所(期1-4)。見せた下書きと、確定した中身の差として出す:
/// 得意先・注文書の日付・希望の納期・商品・数量(単位を含む)・行を足した・行を消した。行の番号と、前と後の書き方を持つ。
/// </summary>
public class IntakeAmendmentTests
{
    private static readonly IntakeCustomer CustomerA = new(Guid.CreateVersion7(), "C0001", "みなも東町ストア");
    private static readonly IntakeCustomer CustomerC = new(Guid.CreateVersion7(), "C0003", "みなも西口商店");
    private static readonly IntakeProduct GreenTea = new(Guid.CreateVersion7(), "P0001", "緑茶 500ml");
    private static readonly IntakeProduct BarleyTea = new(Guid.CreateVersion7(), "P0002", "麦茶 2L");
    private static readonly IntakeProduct RoastedTea = new(Guid.CreateVersion7(), "P0011", "ほうじ茶 2L");
    private static readonly IntakeProduct Beer = new(Guid.CreateVersion7(), "P0023", "ビール 350ml 缶");

    /// <summary>見せた下書き(見本の注文書と同じ形。2行目の候補は P0011 ほうじ茶 2L)。</summary>
    private static readonly IntakeDraft Shown = IntakeDraft.Build(
        IntakeDraftTests.SampleReading(), CustomerA, [], [GreenTea, BarleyTea, RoastedTea, Beer], new DateOnly(2027, 1, 4));

    [Fact(DisplayName = "下書きのまま確定すれば、直した所は無い")]
    public void Nothing_changed_means_no_amendments()
    {
        Assert.Empty(Amend(AsShown()));
    }

    [Fact(DisplayName = "商品を直すと、その行の番号と、前と後の商品(コードと名前)が残る")]
    public void Product_change_is_recorded_with_line_number()
    {
        var confirmed = AsShown() with { Lines = [Line(1, GreenTea, 2), Line(2, BarleyTea, 3), Line(3, Beer, 1)] };

        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Product, 2, "P0011 ほうじ茶 2L", "P0002 麦茶 2L")],
            Amend(confirmed));
    }

    [Fact(DisplayName = "商品の候補が空だった行に商品を入れると、前は空(null)の直した所になる")]
    public void Product_filled_in_from_empty_is_recorded()
    {
        var shown = Shown with { Lines = [Shown.Lines[0] with { Product = null }] };
        var confirmed = AsShown() with { Lines = [Line(1, GreenTea, 2)] };

        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Product, 1, null, "P0001 緑茶 500ml")],
            Amend(confirmed, shown));
    }

    [Fact(DisplayName = "数量を直すと、前と後の数量(単位つき)が残る。同じバラの数でも、単位を変えれば直した所になる")]
    public void Quantity_change_includes_the_unit()
    {
        var more = AsShown() with { Lines = [Line(1, GreenTea, 2), Line(2, RoastedTea, 4), Line(3, Beer, 1)] };
        var inPieces = AsShown() with
        {
            Lines = [Line(1, GreenTea, 2), Line(2, RoastedTea, 18, QuantityUnit.Piece), Line(3, Beer, 1)],
        };

        Assert.Equal([new IntakeAmendment(IntakeAmendmentKind.Quantity, 2, "3ケース", "4ケース")], Amend(more));
        Assert.Equal([new IntakeAmendment(IntakeAmendmentKind.Quantity, 2, "3ケース", "18バラ")], Amend(inPieces));
    }

    [Fact(DisplayName = "数量が読めなかった行に数量を入れると、前は空(null)の直した所になる")]
    public void Quantity_filled_in_from_unread_is_recorded()
    {
        var shown = Shown with { Lines = [Shown.Lines[0] with { Quantity = null }] };
        var confirmed = AsShown() with { Lines = [Line(1, GreenTea, 2)] };

        Assert.Equal([new IntakeAmendment(IntakeAmendmentKind.Quantity, 1, null, "2ケース")], Amend(confirmed, shown));
    }

    [Fact(DisplayName = "得意先を直すと、前と後の得意先(コードと名前)が残る。候補が空だったときは、前は空(null)")]
    public void Customer_change_is_recorded()
    {
        var confirmed = AsShown() with { Customer = CustomerC };

        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Customer, null, "C0001 みなも東町ストア", "C0003 みなも西口商店")],
            Amend(confirmed));
        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Customer, null, null, "C0001 みなも東町ストア")],
            Amend(AsShown(), Shown with { Customer = null }));
    }

    [Fact(DisplayName = "注文書の日付と希望の納期を直すと、前と後の日付(画面の書き方)が残る。納期を消すと、後は空(null)")]
    public void Date_changes_are_recorded()
    {
        var documentDate = AsShown() with { DocumentDate = new DateOnly(2027, 1, 3) };
        var noDeliveryDate = AsShown() with { RequestedDeliveryDate = null };
        var laterDeliveryDate = AsShown() with { RequestedDeliveryDate = new DateOnly(2027, 1, 12) };

        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.DocumentDate, null, "2027/01/04", "2027/01/03")], Amend(documentDate));
        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.RequestedDeliveryDate, null, "2027/01/05", null)], Amend(noDeliveryDate));
        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.RequestedDeliveryDate, null, "2027/01/05", "2027/01/12")],
            Amend(laterDeliveryDate));
    }

    [Fact(DisplayName = "下書きの行を確定に入れなければ、行を消した直した所になる(前は、書いてある品名と数量)")]
    public void Removed_line_is_recorded()
    {
        var confirmed = AsShown() with { Lines = [Line(1, GreenTea, 2), Line(2, RoastedTea, 3)] };

        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.LineRemoved, 3, "缶ビール 350 1ケース", null)],
            Amend(confirmed));
    }

    [Fact(DisplayName = "手で足した行は、行を足した直した所になる。行の番号は、下書きの最後の行の次から数える")]
    public void Added_lines_are_recorded_after_the_last_draft_line()
    {
        var confirmed = AsShown() with
        {
            Lines =
            [
                Line(1, GreenTea, 2),
                Line(null, BarleyTea, 2),
                Line(2, RoastedTea, 3),
                Line(3, Beer, 1),
                Line(null, GreenTea, 5, QuantityUnit.Piece),
            ],
        };

        Assert.Equal(
            [
                new IntakeAmendment(IntakeAmendmentKind.LineAdded, 4, null, "P0002 麦茶 2L 2ケース"),
                new IntakeAmendment(IntakeAmendmentKind.LineAdded, 5, null, "P0001 緑茶 500ml 5バラ"),
            ],
            Amend(confirmed));
    }

    [Fact(DisplayName = "直した所は、得意先・日付 → 下書きの行の順(消した行、商品・数量)→ 足した行、の順に並ぶ")]
    public void Amendments_are_ordered()
    {
        var confirmed = new IntakeConfirmedOrder(
            CustomerC,
            new DateOnly(2027, 1, 3),
            new DateOnly(2027, 1, 6),
            [Line(3, GreenTea, 2), Line(null, BarleyTea, 1), Line(2, BarleyTea, 18, QuantityUnit.Piece)]);

        Assert.Equal(
            [
                new IntakeAmendment(IntakeAmendmentKind.Customer, null, "C0001 みなも東町ストア", "C0003 みなも西口商店"),
                new IntakeAmendment(IntakeAmendmentKind.DocumentDate, null, "2027/01/04", "2027/01/03"),
                new IntakeAmendment(IntakeAmendmentKind.RequestedDeliveryDate, null, "2027/01/05", "2027/01/06"),
                new IntakeAmendment(IntakeAmendmentKind.LineRemoved, 1, "お茶 500ペット 2ケース", null),
                new IntakeAmendment(IntakeAmendmentKind.Product, 2, "P0011 ほうじ茶 2L", "P0002 麦茶 2L"),
                new IntakeAmendment(IntakeAmendmentKind.Quantity, 2, "3ケース", "18バラ"),
                new IntakeAmendment(IntakeAmendmentKind.Product, 3, "P0023 ビール 350ml 缶", "P0001 緑茶 500ml"),
                new IntakeAmendment(IntakeAmendmentKind.Quantity, 3, "1ケース", "2ケース"),
                new IntakeAmendment(IntakeAmendmentKind.LineAdded, 4, null, "P0002 麦茶 2L 1ケース"),
            ],
            Amend(confirmed));
    }

    [Fact(DisplayName = "確定する明細が、下書きに無い行や、同じ行を2回指していれば、差を出さずに失敗を返す")]
    public void Wrong_line_references_fail()
    {
        var missing = AsShown() with { Lines = [Line(4, GreenTea, 2)] };
        var twice = AsShown() with { Lines = [Line(1, GreenTea, 2), Line(1, GreenTea, 3)] };

        Assert.Equal(IntakeErrors.DraftLineNotFound, IntakeAmendments.Between(Shown, missing).Error);
        Assert.Equal(IntakeErrors.DraftLineNotFound, IntakeAmendments.Between(Shown, twice).Error);
    }

    /// <summary>見せた下書きと同じ中身の、確定した中身。</summary>
    private static IntakeConfirmedOrder AsShown() => new(
        CustomerA,
        new DateOnly(2027, 1, 4),
        new DateOnly(2027, 1, 5),
        [Line(1, GreenTea, 2), Line(2, RoastedTea, 3), Line(3, Beer, 1)]);

    private static IntakeConfirmedLine Line(
        int? draftLineNumber, IntakeProduct product, int quantity, QuantityUnit unit = QuantityUnit.Case) =>
        new(draftLineNumber, product, quantity, unit);

    private static IReadOnlyList<IntakeAmendment> Amend(IntakeConfirmedOrder confirmed, IntakeDraft? shown = null)
    {
        var amendments = IntakeAmendments.Between(shown ?? Shown, confirmed);
        Assert.True(amendments.IsSuccess, amendments.Error?.Message);
        return amendments.Value;
    }
}
