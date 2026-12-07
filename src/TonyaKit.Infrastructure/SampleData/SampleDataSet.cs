using TonyaKit.Domain;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Infrastructure.SampleData;

/// <summary>
/// 見本データの中身。会社・店・商品は、すべて架空(docs/02-company.md の決まりで作る)。
/// 期1-1は、会社の設定1・得意先8・商品30(8%と10%が混ざる)・倉庫1と棚5・初めの在庫・得意先ごとの単価・利用者5。
/// 一覧は、docs/02-company.md の「見本データの一覧」にある(ここを変えたら、一覧も直す)。
/// </summary>
internal static class SampleDataSet
{
    public const string CompanyName = "株式会社みなも商会";

    /// <summary>
    /// S07(得意先Cの受注で、在庫が足りなくなる)に使う商品。初めの在庫を、1ケースに足りない数にしてある。
    /// </summary>
    public const string ShortStockProductCode = "P0012";

    /// <summary>初めの在庫の受け払い(調整)に残すメモ。</summary>
    public const string InitialStockNote = "見本の初めの在庫";

    /// <summary>
    /// 会社の設定の見本。住所・電話・登録番号は、docs/02 の決まりの形(架空の地名・000 の番号・見本と分かる登録番号)。
    /// 登録番号は、法人番号の検査用の数字が合わない値にしてある(実在の法人の番号と重ならないように)。
    /// </summary>
    public static readonly CompanySettingsInput CompanySettings = new(
        CompanyName,
        Address: "〒000-0000 架空県みなも市港町1-2-3",
        Phone: "000-0000-0000",
        RegistrationNumber: "T0000000000001",
        RoundingMode: RoundingMode.Floor);

    /// <summary>
    /// 得意先。C0001〜C0003 が、筋書き(docs/04-scenario.md)の得意先A・B・C に当たる。
    /// 得意先A=20日締め/得意先B=月末締め/得意先C=都度請求。ほかの5つは、締日と回収の期日を散らしてある。
    /// </summary>
    public static readonly IReadOnlyList<SampleCustomer> Customers =
    [
        // 得意先A(小売店。振込で入金)
        new(
            "C0001",
            "みなも東町ストア",
            BillingMethod.Closing,
            DayOfMonth.Of(20).Value,
            CollectionDue.EndOfNextMonth,
            [new ShipToInput("本店", "〒000-0000 架空県みなも市東町1-1", "000-0000-0000")]),

        // 得意先B(飲食店。取引先の窓口を使う)
        new(
            "C0002",
            "食堂みなも亭",
            BillingMethod.Closing,
            DayOfMonth.EndOfMonth,
            CollectionDue.EndOfNextMonth,
            [new ShipToInput("本店", "〒000-0000 架空県みなも市港町2-5", "000-0000-0000")]),

        // 得意先C(小売店)
        new(
            "C0003",
            "みなも西口商店",
            BillingMethod.PerSale,
            null,
            CollectionDue.EndOfNextMonth,
            [new ShipToInput("本店", "〒000-0000 架空県みなも市西口3-8", "000-0000-0000")]),

        new(
            "C0004",
            "みなも北町マート",
            BillingMethod.Closing,
            DayOfMonth.Of(20).Value,
            new CollectionDue(1, DayOfMonth.Of(10).Value),
            [new ShipToInput("本店", "〒000-0000 架空県みなも市北町4-2", "000-0000-0000")]),

        // 納品先が2つある得意先
        new(
            "C0005",
            "居酒屋みなも浜",
            BillingMethod.Closing,
            DayOfMonth.EndOfMonth,
            CollectionDue.EndOfNextMonth,
            [
                new ShipToInput("本店", "〒000-0000 架空県みなも市浜町5-10", "000-0000-0000"),
                new ShipToInput("駅前店", "〒000-0000 架空県みなも市駅前2-1", "000-0000-0000"),
            ]),

        new(
            "C0006",
            "喫茶みなも坂",
            BillingMethod.PerSale,
            null,
            CollectionDue.EndOfNextMonth,
            [new ShipToInput("本店", "〒000-0000 架空県みなも市坂上6-3", "000-0000-0000")]),

        new(
            "C0007",
            "みなも南町ストア",
            BillingMethod.Closing,
            DayOfMonth.EndOfMonth,
            new CollectionDue(2, DayOfMonth.Of(10).Value),
            [new ShipToInput("本店", "〒000-0000 架空県みなも市南町7-1", "000-0000-0000")]),

        new(
            "C0008",
            "洋食みなも軒",
            BillingMethod.Closing,
            DayOfMonth.Of(20).Value,
            CollectionDue.EndOfNextMonth,
            [new ShipToInput("本店", "〒000-0000 架空県みなも市本町8-6", "000-0000-0000")]),
    ];

    /// <summary>
    /// 商品。飲食料品は軽減(8%)、酒類と日用雑貨は標準(10%)。単価は税抜。入数は、1ケースに入るバラの数。
    /// 棚と初めの在庫(バラの数)も、ここで決める。
    /// </summary>
    public static readonly IReadOnlyList<SampleProduct> Products =
    [
        new("P0001", "緑茶 500ml", TaxCategory.Reduced, 89.50m, 24, "A-01", 240),
        new("P0002", "麦茶 2L", TaxCategory.Reduced, 158m, 6, "A-01", 60),
        new("P0003", "食塩 1kg", TaxCategory.Reduced, 128m, 20, "A-02", 100),
        new("P0004", "上白糖 1kg", TaxCategory.Reduced, 228m, 20, "A-02", 100),
        new("P0005", "濃口しょうゆ 1L", TaxCategory.Reduced, 298m, 12, "A-02", 72),
        new("P0006", "サラダ油 1kg", TaxCategory.Reduced, 398m, 10, "A-02", 50),
        new("P0007", "清酒 1.8L", TaxCategory.Standard, 1980m, 6, "B-01", 36),
        new("P0008", "食器用洗剤 詰替", TaxCategory.Standard, 178m, 24, "B-02", 120),
        new("P0009", "ティッシュペーパー 5箱", TaxCategory.Standard, 328m, 12, "B-02", 60),
        new("P0010", "食品用ラップ 30cm", TaxCategory.Standard, 198m, 30, "B-02", 90),
        new("P0011", "ほうじ茶 2L", TaxCategory.Reduced, 168m, 6, "A-01", 60),

        // S07 で在庫が足りなくなる商品(1ケース6本に足りない、4本だけ)
        new(ShortStockProductCode, "ミネラルウォーター 2L", TaxCategory.Reduced, 98m, 6, "A-01", 4),
        new("P0013", "炭酸水 500ml", TaxCategory.Reduced, 72.50m, 24, "A-01", 120),
        new("P0014", "オレンジジュース 1L", TaxCategory.Reduced, 238m, 6, "A-01", 36),
        new("P0015", "即席みそ汁 10食", TaxCategory.Reduced, 298m, 10, "A-03", 50),
        new("P0016", "白米 5kg", TaxCategory.Reduced, 3280m, 1, "A-03", 20),
        new("P0017", "乾麺 そば 500g", TaxCategory.Reduced, 248m, 20, "A-03", 100),
        new("P0018", "カップ麺 しょうゆ味", TaxCategory.Reduced, 128m, 12, "A-03", 96),
        new("P0019", "さば水煮缶 190g", TaxCategory.Reduced, 198m, 24, "A-03", 96),
        new("P0020", "米みそ 1kg", TaxCategory.Reduced, 358m, 8, "A-02", 40),
        new("P0021", "マヨネーズ 450g", TaxCategory.Reduced, 268m, 20, "A-02", 60),
        new("P0022", "ポテトチップス 塩味 60g", TaxCategory.Reduced, 98m, 12, "A-03", 72),
        new("P0023", "ビール 350ml 缶", TaxCategory.Standard, 198m, 24, "B-01", 240),
        new("P0024", "焼酎 25度 1.8L", TaxCategory.Standard, 1680m, 6, "B-01", 24),
        new("P0025", "赤ワイン 750ml", TaxCategory.Standard, 980m, 12, "B-01", 24),
        new("P0026", "トイレットペーパー 12ロール", TaxCategory.Standard, 498m, 8, "B-02", 40),
        new("P0027", "キッチンペーパー 2ロール", TaxCategory.Standard, 228m, 24, "B-02", 72),
        new("P0028", "ごみ袋 45L 50枚", TaxCategory.Standard, 298m, 20, "B-02", 60),
        new("P0029", "ハンドソープ 詰替", TaxCategory.Standard, 248m, 24, "B-02", 48),
        new("P0030", "洗濯用洗剤 詰替", TaxCategory.Standard, 358m, 12, "B-02", 36),
    ];

    /// <summary>倉庫と棚。A-01 飲料/A-02 調味料/A-03 米・麺・缶詰・菓子/B-01 酒類/B-02 日用雑貨。</summary>
    public static readonly SampleWarehouse Warehouse = new("W01", "港町倉庫", ["A-01", "A-02", "A-03", "B-01", "B-02"]);

    /// <summary>得意先ごとの単価(税抜)。得意先A・B と、ほか1つ。ふだんの単価より安い。</summary>
    public static readonly IReadOnlyList<SampleCustomerPrice> CustomerPrices =
    [
        new("C0001", "P0002", 150m),
        new("C0001", "P0013", 70.50m),
        new("C0002", "P0005", 280m),
        new("C0002", "P0006", 378m),
        new("C0002", "P0007", 1880m),
        new("C0005", "P0023", 188m),
    ];

    /// <summary>税率の表。標準10%・軽減8%。どちらも 2019-10-01 から。</summary>
    public static readonly IReadOnlyList<SampleTaxRate> TaxRates =
    [
        new(TaxCategory.Standard, new DateOnly(2019, 10, 1), 10m),
        new(TaxCategory.Reduced, new DateOnly(2019, 10, 1), 8m),
    ];

    /// <summary>利用者。取引先の2人は、別々の得意先に結びつける。</summary>
    public static readonly IReadOnlyList<SampleUser> Users =
    [
        new(SampleAccounts.Office, "事務(見本)", UserRole.Office, null),
        new(SampleAccounts.Warehouse, "倉庫(見本)", UserRole.Warehouse, null),
        new(SampleAccounts.Admin, "管理者(見本)", UserRole.Admin, null),
        new(SampleAccounts.PartnerA, "得意先Aの担当(見本)", UserRole.Partner, "C0001"),
        new(SampleAccounts.PartnerB, "得意先Bの担当(見本)", UserRole.Partner, "C0002"),
    ];
}

/// <summary>見本の得意先。納品先は1つ以上(はじめのものを、得意先を作るときに渡す)。</summary>
internal sealed record SampleCustomer(
    string Code,
    string Name,
    BillingMethod BillingMethod,
    DayOfMonth? ClosingDay,
    CollectionDue CollectionDue,
    IReadOnlyList<ShipToInput> ShipTos)
{
    public CustomerInput ToInput() => new(Code, Name, BillingMethod, ClosingDay, CollectionDue);
}

/// <summary>見本の商品。置く棚と、初めの在庫(バラの数)も持つ。</summary>
internal sealed record SampleProduct(
    string Code,
    string Name,
    TaxCategory TaxCategory,
    decimal UnitPrice,
    int UnitsPerCase,
    string LocationCode,
    int InitialStock);

internal sealed record SampleWarehouse(string Code, string Name, IReadOnlyList<string> LocationCodes);

internal sealed record SampleCustomerPrice(string CustomerCode, string ProductCode, decimal UnitPrice);

internal sealed record SampleTaxRate(TaxCategory TaxCategory, DateOnly EffectiveFrom, decimal Percent);

internal sealed record SampleUser(string UserName, string DisplayName, string Role, string? CustomerCode);
