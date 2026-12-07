using TonyaKit.Domain;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.MasterData;

namespace TonyaKit.Infrastructure.SampleData;

/// <summary>
/// 見本データの中身。会社・店・商品は、すべて架空(docs/02-company.md の決まりで作る)。
/// 期0は、会社の設定1・得意先3・商品10(8%と10%が混ざる)・利用者5。
/// </summary>
internal static class SampleDataSet
{
    public const string CompanyName = "株式会社みなも商会";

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
    /// 得意先。筋書き(docs/04-scenario.md)の、得意先A・B・C に当たる。
    /// 得意先A=20日締め/得意先B=月末締め/得意先C=都度請求。回収の期日は、どれも翌月の末日。
    /// </summary>
    public static readonly IReadOnlyList<SampleCustomer> Customers =
    [
        // 得意先A(小売店)
        new(
            "C0001",
            "みなも東町ストア",
            BillingMethod.Closing,
            DayOfMonth.Of(20).Value,
            CollectionDue.EndOfNextMonth,
            new ShipToInput("本店", "〒000-0000 架空県みなも市東町1-1", "000-0000-0000")),

        // 得意先B(飲食店)
        new(
            "C0002",
            "食堂みなも亭",
            BillingMethod.Closing,
            DayOfMonth.EndOfMonth,
            CollectionDue.EndOfNextMonth,
            new ShipToInput("本店", "〒000-0000 架空県みなも市港町2-5", "000-0000-0000")),

        // 得意先C(小売店)
        new(
            "C0003",
            "みなも西口商店",
            BillingMethod.PerSale,
            null,
            CollectionDue.EndOfNextMonth,
            new ShipToInput("本店", "〒000-0000 架空県みなも市西口3-8", "000-0000-0000")),
    ];

    /// <summary>商品。飲食料品は軽減(8%)、酒類と日用雑貨は標準(10%)。単価は税抜。入数は、1ケースに入るバラの数。</summary>
    public static readonly IReadOnlyList<SampleProduct> Products =
    [
        new("P0001", "緑茶 500ml", TaxCategory.Reduced, 89.50m, 24),
        new("P0002", "麦茶 2L", TaxCategory.Reduced, 158m, 6),
        new("P0003", "食塩 1kg", TaxCategory.Reduced, 128m, 20),
        new("P0004", "上白糖 1kg", TaxCategory.Reduced, 228m, 20),
        new("P0005", "濃口しょうゆ 1L", TaxCategory.Reduced, 298m, 12),
        new("P0006", "サラダ油 1kg", TaxCategory.Reduced, 398m, 10),
        new("P0007", "清酒 1.8L", TaxCategory.Standard, 1980m, 6),
        new("P0008", "食器用洗剤 詰替", TaxCategory.Standard, 178m, 24),
        new("P0009", "ティッシュペーパー 5箱", TaxCategory.Standard, 328m, 12),
        new("P0010", "食品用ラップ 30cm", TaxCategory.Standard, 198m, 30),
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

internal sealed record SampleCustomer(
    string Code,
    string Name,
    BillingMethod BillingMethod,
    DayOfMonth? ClosingDay,
    CollectionDue CollectionDue,
    ShipToInput ShipTo)
{
    public CustomerInput ToInput() => new(Code, Name, BillingMethod, ClosingDay, CollectionDue);
}

internal sealed record SampleProduct(string Code, string Name, TaxCategory TaxCategory, decimal UnitPrice, int UnitsPerCase);

internal sealed record SampleTaxRate(TaxCategory TaxCategory, DateOnly EffectiveFrom, decimal Percent);

internal sealed record SampleUser(string UserName, string DisplayName, string Role, string? CustomerCode);
