using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Domain.Tests.OrderIntake;

/// <summary>
/// 注文書の取り込みの下書きの作り方(期1-4)。読み取りの結果に、マスタと呼び名の表を当てる:
/// 得意先の候補はコードで、無ければ名前で引く。明細の商品は、呼び名の表が先、なければ読み取り役の候補(使えない商品は空)。
/// 数量と単位は読み取りのまま。注文書の日付は読み取りのまま(読めなければ今日)。
/// </summary>
public class IntakeDraftTests
{
    private static readonly DateOnly Today = new(2027, 1, 4);

    // 全角・半角のまぎらわしい文字は、文字の番号で作る(テストを読む人が取り違えないように)
    private static readonly string FullWidthSpace = char.ConvertFromUtf32(0x3000);
    private static readonly string FullWidthTwo = char.ConvertFromUtf32(0xFF12);
    private static readonly string HalfWidthSutoa = char.ConvertFromUtf32(0xFF7D) + char.ConvertFromUtf32(0xFF84) + char.ConvertFromUtf32(0xFF71);

    private static readonly IntakeCustomer CustomerA = new(Guid.CreateVersion7(), "C0001", "みなも東町ストア");
    private static readonly IntakeCustomer CustomerC = new(Guid.CreateVersion7(), "C0003", "みなも西口商店");
    private static readonly IntakeProduct GreenTea = new(Guid.CreateVersion7(), "P0001", "緑茶 500ml");
    private static readonly IntakeProduct BarleyTea = new(Guid.CreateVersion7(), "P0002", "麦茶 2L");
    private static readonly IntakeProduct RoastedTea = new(Guid.CreateVersion7(), "P0011", "ほうじ茶 2L");
    private static readonly IntakeProduct Beer = new(Guid.CreateVersion7(), "P0023", "ビール 350ml 缶");

    private static readonly IntakeProduct[] Products = [GreenTea, BarleyTea, RoastedTea, Beer];

    [Fact(DisplayName = "得意先の候補は、読み取り役の候補のコードで引く(書いてある名前が違っても)")]
    public void Customer_is_found_by_code_first()
    {
        var found = IntakeDraft.FindCustomer(new OrderDocumentReadingCustomer("みなも西口商店", " C0001 "), [CustomerA, CustomerC]);

        Assert.Equal(CustomerA, found);
    }

    [Fact(DisplayName = "コードが無いか、そのコードの得意先が無ければ、書いてある名前で引く。名前は、そろえた形で比べる")]
    public void Customer_is_found_by_name_without_a_known_code()
    {
        Assert.Equal(CustomerA, IntakeDraft.FindCustomer(new OrderDocumentReadingCustomer("みなも東町ストア", null), [CustomerA, CustomerC]));
        Assert.Equal(CustomerA, IntakeDraft.FindCustomer(new OrderDocumentReadingCustomer("みなも東町ストア", "C9999"), [CustomerA, CustomerC]));

        // 前後の空白(全角を含む)と、半角のカタカナは、そろえてから比べる
        Assert.Equal(
            CustomerA,
            IntakeDraft.FindCustomer(
                new OrderDocumentReadingCustomer($"{FullWidthSpace}みなも東町{HalfWidthSutoa} ", null), [CustomerA, CustomerC]));
    }

    [Fact(DisplayName = "名前が合う得意先が無いか、2つ以上あれば、得意先の候補は空(人が選ぶ)。得意先が読めなければ、空")]
    public void Customer_is_empty_when_not_found_or_ambiguous()
    {
        var sameName = new IntakeCustomer(Guid.CreateVersion7(), "C0099", "みなも東町ストア");

        Assert.Null(IntakeDraft.FindCustomer(new OrderDocumentReadingCustomer("架空の店", null), [CustomerA, CustomerC]));
        Assert.Null(IntakeDraft.FindCustomer(new OrderDocumentReadingCustomer("みなも東町ストア", null), [CustomerA, sameName]));
        Assert.Null(IntakeDraft.FindCustomer(new OrderDocumentReadingCustomer(" ", null), [CustomerA, CustomerC]));
        Assert.Null(IntakeDraft.FindCustomer(null, [CustomerA, CustomerC]));
    }

    [Fact(DisplayName = "明細には、読み取り役の候補を当てる(出どころ:読み取り役)。数量・単位・書き方・日付・読めなかった所は、読み取りのまま")]
    public void Draft_uses_the_reader_candidates()
    {
        var reading = SampleReading() with { UnreadableParts = ["備考の欄"] };

        var draft = IntakeDraft.Build(reading, CustomerA, [], Products, Today);

        Assert.Equal(CustomerA, draft.Customer);
        Assert.Equal("みなも東町ストア", draft.CustomerWrittenName);
        Assert.Equal(new DateOnly(2027, 1, 4), draft.DocumentDate);
        Assert.Equal(new DateOnly(2027, 1, 5), draft.RequestedDeliveryDate);
        Assert.Equal(
            [
                new IntakeDraftLine(1, "お茶 500ペット", 2, QuantityUnit.Case, GreenTea, IntakeProductSource.Reader),
                new IntakeDraftLine(2, "麦茶 2リットル", 3, QuantityUnit.Case, RoastedTea, IntakeProductSource.Reader),
                new IntakeDraftLine(3, "缶ビール 350", 1, QuantityUnit.Case, Beer, IntakeProductSource.Reader),
            ],
            draft.Lines);
        Assert.Equal(["備考の欄"], draft.UnreadableParts);
    }

    [Fact(DisplayName = "呼び名の表にある書き方は、読み取り役の候補より先に、その商品を当てる(出どころ:呼び名の表)。書き方は、そろえた形で引く")]
    public void Alias_comes_before_the_reader_candidate()
    {
        var alias = Alias(CustomerA, "麦茶 2リットル", BarleyTea);
        var reading = SampleReading() with
        {
            Lines =
            [
                new OrderDocumentReadingLine("お茶 500ペット", 2, QuantityUnit.Case, "P0001"),
                new OrderDocumentReadingLine($" 麦茶{FullWidthSpace}{FullWidthSpace}{FullWidthTwo}リットル ", 3, QuantityUnit.Case, "P0011"),
            ],
        };

        var draft = IntakeDraft.Build(reading, CustomerA, [alias], Products, Today);

        Assert.Equal((GreenTea, IntakeProductSource.Reader), (draft.Lines[0].Product, draft.Lines[0].ProductSource));
        Assert.Equal((BarleyTea, IntakeProductSource.Alias), (draft.Lines[1].Product, draft.Lines[1].ProductSource));

        // 書き方は、読み取りのまま見せる(そろえた形は、引くときだけに使う)
        Assert.Equal($" 麦茶{FullWidthSpace}{FullWidthSpace}{FullWidthTwo}リットル ", draft.Lines[1].WrittenName);
    }

    [Fact(DisplayName = "ほかの得意先の呼び名は当てない。得意先の候補が無いときも、呼び名の表は当てない")]
    public void Alias_is_per_customer()
    {
        var aliasOfC = Alias(CustomerC, "麦茶 2リットル", BarleyTea);
        var aliasOfA = Alias(CustomerA, "麦茶 2リットル", BarleyTea);

        var otherCustomer = IntakeDraft.Build(SampleReading(), CustomerA, [aliasOfC], Products, Today);
        var noCustomer = IntakeDraft.Build(SampleReading(), null, [aliasOfA], Products, Today);

        Assert.Equal((RoastedTea, IntakeProductSource.Reader), (otherCustomer.Lines[1].Product, otherCustomer.Lines[1].ProductSource));
        Assert.Equal((RoastedTea, IntakeProductSource.Reader), (noCustomer.Lines[1].Product, noCustomer.Lines[1].ProductSource));
        Assert.Null(noCustomer.Customer);
    }

    [Fact(DisplayName = "読み取り役の候補が無いか、使えない商品(マスタに無い)なら、商品は空(出どころ:読み取り役)")]
    public void Missing_or_unusable_candidate_leaves_the_product_empty()
    {
        var reading = SampleReading() with
        {
            Lines =
            [
                new OrderDocumentReadingLine("お茶 500ペット", 2, QuantityUnit.Case, null),
                new OrderDocumentReadingLine("麦茶 2リットル", 3, QuantityUnit.Case, "P9999"),
                new OrderDocumentReadingLine("缶ビール 350", 1, QuantityUnit.Case, " "),
            ],
        };

        var draft = IntakeDraft.Build(reading, CustomerA, [], Products, Today);

        Assert.All(draft.Lines, line => Assert.Equal(((IntakeProduct?)null, IntakeProductSource.Reader), (line.Product, line.ProductSource)));
    }

    [Fact(DisplayName = "呼び名の表の商品が使えなければ(使える商品に無ければ)、読み取り役の候補にする")]
    public void Unusable_alias_product_falls_back_to_the_reader_candidate()
    {
        var unusable = new IntakeProduct(Guid.CreateVersion7(), "P0099", "取り扱いをやめた商品");
        var alias = Alias(CustomerA, "麦茶 2リットル", unusable);

        var draft = IntakeDraft.Build(SampleReading(), CustomerA, [alias], Products, Today);

        Assert.Equal((RoastedTea, IntakeProductSource.Reader), (draft.Lines[1].Product, draft.Lines[1].ProductSource));
    }

    [Fact(DisplayName = "注文書の日付が読めなければ、今日(取り込んだ日)にする。希望の納期と数量は、読めなければ空のまま")]
    public void Unread_document_date_becomes_today()
    {
        var reading = SampleReading() with
        {
            DocumentDate = null,
            RequestedDeliveryDate = null,
            Lines = [new OrderDocumentReadingLine("お茶 500ペット", null, QuantityUnit.Piece, "P0001")],
        };

        var draft = IntakeDraft.Build(reading, CustomerA, [], Products, Today);

        Assert.Equal(Today, draft.DocumentDate);
        Assert.Null(draft.RequestedDeliveryDate);
        Assert.Equal(((int?)null, QuantityUnit.Piece), (draft.Lines[0].Quantity, draft.Lines[0].Unit));
    }

    [Fact(DisplayName = "得意先も明細も読めなかった結果からは、空の下書き(読めなかった所だけ)ができる")]
    public void Unreadable_result_makes_an_empty_draft()
    {
        var reading = new OrderDocumentReading(null, null, null, [], ["読めませんでした。"]);

        var draft = IntakeDraft.Build(reading, IntakeDraft.FindCustomer(reading.Customer, [CustomerA]), [], Products, Today);

        Assert.Null(draft.Customer);
        Assert.Null(draft.CustomerWrittenName);
        Assert.Equal(Today, draft.DocumentDate);
        Assert.Empty(draft.Lines);
        Assert.Equal(["読めませんでした。"], draft.UnreadableParts);
    }

    [Fact(DisplayName = "確定する明細は、下書きの行を1回ずつだけ指せる(手で足した行は、どの行も指さない)")]
    public void Confirmed_lines_must_point_at_draft_lines_once()
    {
        var draft = IntakeDraft.Build(SampleReading(), CustomerA, [], Products, Today);

        Assert.True(draft.CheckLineReferences([1, null, 3, null]).IsSuccess);
        Assert.True(draft.CheckLineReferences([]).IsSuccess);
        Assert.Equal(IntakeErrors.DraftLineNotFound, draft.CheckLineReferences([4]).Error);
        Assert.Equal(IntakeErrors.DraftLineNotFound, draft.CheckLineReferences([0]).Error);
        Assert.Equal(IntakeErrors.DraftLineNotFound, draft.CheckLineReferences([2, 2]).Error);
    }

    /// <summary>見本の注文書(得意先A・1/4付)の読み取りの結果と同じ形(2行目の候補は、わざと P0011)。</summary>
    internal static OrderDocumentReading SampleReading() => new(
        new DateOnly(2027, 1, 4),
        new DateOnly(2027, 1, 5),
        new OrderDocumentReadingCustomer("みなも東町ストア", "C0001"),
        [
            new OrderDocumentReadingLine("お茶 500ペット", 2, QuantityUnit.Case, "P0001"),
            new OrderDocumentReadingLine("麦茶 2リットル", 3, QuantityUnit.Case, "P0011"),
            new OrderDocumentReadingLine("缶ビール 350", 1, QuantityUnit.Case, "P0023"),
        ],
        []);

    private static CustomerProductAlias Alias(IntakeCustomer customer, string writtenName, IntakeProduct product) =>
        CustomerProductAlias.Create(
            Guid.CreateVersion7(), customer.Id, writtenName, product.Id, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero)).Value;
}
