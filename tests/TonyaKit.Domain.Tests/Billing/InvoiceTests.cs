using TonyaKit.Domain.Billing;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.Sales;
using TonyaKit.Domain.Tax;
using TonyaKit.Domain.Tests.Tax;
using static TonyaKit.Domain.Tests.Sales.SalesTestData;

namespace TonyaKit.Domain.Tests.Billing;

/// <summary>請求書(適格請求書)の発行と取り消し。</summary>
public class InvoiceTests
{
    private static readonly DateOnly October2019 = new(2019, 10, 1);

    private static readonly TaxRateTable Rates = new(
    [
        TaxRateTests.Rate(TaxCategory.Standard, October2019, 10m),
        TaxRateTests.Rate(TaxCategory.Reduced, October2019, 8m),
    ]);

    private static readonly DateTimeOffset IssuedAt = new(2027, 1, 20, 10, 0, 0, TimeSpan.FromHours(9));

    private static readonly ClosingPeriod January20 = ClosingPeriod.Of(DayOfMonth.Of(20).Value, new DateOnly(2027, 1, 20)).Value;

    private static readonly InvoiceIssuer Issuer = new(
        "株式会社みなも商会", "〒000-0000 架空県みなも市港町1-2-3", "000-0000-0000", "T0000000000001");

    private static readonly InvoiceRecipient ClosingRecipient = new(
        CustomerId, "みなも東町ストア", "〒000-0000 架空県みなも市東町1-1", BillingMethod.Closing);

    private static readonly Dictionary<Guid, InvoiceProduct> Products = new()
    {
        [ProductId] = new InvoiceProduct("P0001", "緑茶 500ml"),
        [OtherProductId] = new InvoiceProduct("P0008", "食器用洗剤 詰替"),
    };

    [Fact(DisplayName = "締めの請求書は、売上の行を、売上の日・番号の順に写す。返品と赤はマイナス、黒はプラスの行で、元の売上の日と番号も載せる")]
    public void Closing_invoice_copies_sales_returns_and_corrections()
    {
        var (sales, originals) = JanuarySales();

        var invoice = Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0001", ClosingInput(), Source(sales, originals)).Value;

        Assert.Equal(
            [
                (1, "SA-2701-0001", SaleKind.Shipment, "2027-01-04", null, null, "P0001", 24, 89.50m, 2_148m, 8m),
                (2, "SA-2701-0001", SaleKind.Shipment, "2027-01-04", null, null, "P0008", 6, 178m, 1_068m, 10m),
                (3, "SA-2701-0002", SaleKind.Shipment, "2027-01-04", null, null, "P0001", 24, 89.50m, 2_148m, 8m),
                (4, "SA-2701-0002", SaleKind.Shipment, "2027-01-04", null, null, "P0008", 6, 178m, 1_068m, 10m),
                (5, "SA-2701-0004", SaleKind.Reversal, "2027-01-04", "SA-2701-0002", "2027-01-04", "P0001", -24, 89.50m, -2_148m, 8m),
                (6, "SA-2701-0004", SaleKind.Reversal, "2027-01-04", "SA-2701-0002", "2027-01-04", "P0008", -6, 178m, -1_068m, 10m),
                (7, "SA-2701-0005", SaleKind.Correction, "2027-01-04", "SA-2701-0002", "2027-01-04", "P0001", 24, 85m, 2_040m, 8m),
                (8, "SA-2701-0005", SaleKind.Correction, "2027-01-04", "SA-2701-0002", "2027-01-04", "P0008", 6, 178m, 1_068m, 10m),
                (9, "SA-2701-0003", SaleKind.Return, "2027-01-15", "SA-2701-0001", "2027-01-04", "P0008", -1, 178m, -178m, 10m),
            ],
            invoice.Lines.Select(line => (
                line.LineNumber,
                line.SaleNumber,
                line.SaleKind,
                line.SalesDate.ToString("yyyy-MM-dd"),
                line.OriginalSaleNumber,
                line.OriginalSalesDate?.ToString("yyyy-MM-dd"),
                line.ProductCode,
                line.Quantity,
                line.UnitPrice,
                line.Amount,
                line.TaxPercent)));
        Assert.Equal("緑茶 500ml", invoice.Lines[0].ProductName);
        Assert.True(invoice.Lines[0].IsReducedRate);
        Assert.False(invoice.Lines[1].IsReducedRate);

        // 10%:1,068 + 1,068 − 1,068 + 1,068 − 178 = 1,958円 → 195.8円 → 195円
        // 8%:2,148 + 2,148 − 2,148 + 2,040 = 4,188円 → 335.04円 → 335円
        Assert.Equal(
            [(TaxCategory.Standard, 10m, 1_958m, 195m), (TaxCategory.Reduced, 8m, 4_188m, 335m)],
            invoice.TaxSummaries.Select(summary => (summary.TaxCategory, summary.TaxPercent, summary.TaxableAmount, summary.TaxAmount)));
        Assert.Equal((6_146m, 530m, 6_676m), (invoice.TaxableAmount, invoice.TaxAmount, invoice.TotalAmount));

        Assert.Equal(sales.Select(sale => sale.Id).Order(), invoice.Sales.Select(link => link.SaleId).Order());
        Assert.All(invoice.Sales, link => Assert.False(link.IsCancelled));
    }

    [Fact(DisplayName = "請求書は、発行した時の会社・宛名・期間・期日・端数処理を写して持つ")]
    public void Invoice_keeps_the_heading_as_issued()
    {
        var invoice = Invoice.Issue(
            Guid.CreateVersion7(),
            "IV-2701-0001",
            ClosingInput() with { Issuer = Issuer with { RegistrationNumber = " T0000000000001 " } },
            Source([ShippedSale()])).Value;

        Assert.Equal(
            ("IV-2701-0001", InvoiceStatus.Issued, BillingMethod.Closing, CustomerId),
            (invoice.Number, invoice.Status, invoice.BillingMethod, invoice.CustomerId));
        Assert.Equal(
            (new DateOnly(2027, 1, 20), (DateOnly?)new DateOnly(2027, 1, 20), (DateOnly?)new DateOnly(2026, 12, 21), new DateOnly(2027, 2, 28)),
            (invoice.IssueDate, invoice.ClosingDate, invoice.PeriodStart, invoice.DueDate));
        Assert.Equal(
            ("株式会社みなも商会", "〒000-0000 架空県みなも市港町1-2-3", "000-0000-0000", "T0000000000001"),
            (invoice.IssuerName, invoice.IssuerAddress, invoice.IssuerPhone, invoice.RegistrationNumber));
        Assert.Equal(("みなも東町ストア", "〒000-0000 架空県みなも市東町1-1"), (invoice.CustomerName, invoice.BillingAddress));
        Assert.Equal((RoundingMode.Floor, IssuedAt), (invoice.RoundingMode, invoice.IssuedAt));
        Assert.Null(invoice.CancelledAt);
        Assert.Null(invoice.ReplacesInvoiceId);
        Assert.Null(invoice.ReplacesInvoiceNumber);
    }

    [Fact(DisplayName = "返品の行の税率は、元の売上の日の税率(返品の日に税率が変わっていても、元の取引の税率で返す)")]
    public void Return_uses_the_rate_on_the_original_sales_date()
    {
        var rates = new TaxRateTable(
        [
            TaxRateTests.Rate(TaxCategory.Standard, October2019, 10m),
            TaxRateTests.Rate(TaxCategory.Standard, new DateOnly(2027, 1, 10), 12m),
            TaxRateTests.Rate(TaxCategory.Reduced, October2019, 8m),
        ]);
        var original = ShippedSale();
        var returned = ReturnOf(original, "SA-2701-0003", new DateOnly(2027, 1, 15), (original.Lines[1].Id, 1));

        var invoice = Invoice.Issue(
            Guid.CreateVersion7(),
            "IV-2701-0001",
            ClosingInput(),
            Source([returned], Originals(original)) with { TaxRates = rates }).Value;

        var line = Assert.Single(invoice.Lines);
        Assert.Equal((SaleKind.Return, 10m), (line.SaleKind, line.TaxPercent));
        var summary = Assert.Single(invoice.TaxSummaries);
        Assert.Equal((-178m, -17m), (summary.TaxableAmount, summary.TaxAmount));
    }

    [Fact(DisplayName = "都度請求の請求書は、売上1件で、締めの期間を持たない(回収の期日は渡したとおり)")]
    public void Per_sale_invoice_has_one_sale_and_no_period()
    {
        var sale = ShippedSale();

        var invoice = Invoice.Issue(
            Guid.CreateVersion7(),
            "IV-2701-0002",
            PerSaleInput(),
            Source([sale])).Value;

        Assert.Equal(BillingMethod.PerSale, invoice.BillingMethod);
        Assert.Null(invoice.ClosingDate);
        Assert.Null(invoice.PeriodStart);
        Assert.Equal(new DateOnly(2027, 2, 28), invoice.DueDate);
        Assert.Equal(sale.Id, Assert.Single(invoice.Sales).SaleId);
        Assert.Equal(2, invoice.Lines.Count);
    }

    [Theory(DisplayName = "登録番号が無い(形が合わない)会社は、請求書を出せない")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("T000000000000")]
    [InlineData("10000000000001")]
    public void Registration_number_is_required(string? registrationNumber)
    {
        var issued = Invoice.Issue(
            Guid.CreateVersion7(),
            "IV-2701-0001",
            ClosingInput() with { Issuer = Issuer with { RegistrationNumber = registrationNumber } },
            Source([ShippedSale()]));

        Assert.Equal(BillingErrors.RegistrationNumberRequired, issued.Error);
    }

    [Fact(DisplayName = "請求する売上が無ければ、請求書を出せない")]
    public void Invoice_needs_sales()
    {
        var issued = Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0001", ClosingInput(), Source([]));

        Assert.Equal(BillingErrors.NoSalesToInvoice, issued.Error);
    }

    [Fact(DisplayName = "締めの日が来る前には、その締めの請求書を出せない(締めの日の当日からは出せる)")]
    public void Closing_invoice_waits_for_the_closing_date()
    {
        var early = Invoice.Issue(
            Guid.CreateVersion7(), "IV-2701-0001", ClosingInput() with { IssueDate = new DateOnly(2027, 1, 19) }, Source([ShippedSale()]));
        var onTheDay = Invoice.Issue(
            Guid.CreateVersion7(), "IV-2701-0001", ClosingInput() with { IssueDate = new DateOnly(2027, 1, 20) }, Source([ShippedSale()]));

        Assert.Equal(BillingErrors.ClosingDateNotReached, early.Error);
        Assert.True(onTheDay.IsSuccess);
    }

    [Fact(DisplayName = "売上の日に使える税率が、税率の表に無ければ、請求書を出せない")]
    public void Missing_tax_rate_is_reported()
    {
        var standardOnly = new TaxRateTable([TaxRateTests.Rate(TaxCategory.Standard, October2019, 10m)]);

        var issued = Invoice.Issue(
            Guid.CreateVersion7(), "IV-2701-0001", ClosingInput(), Source([ShippedSale()]) with { TaxRates = standardOnly });

        Assert.Equal(TaxErrors.RateNotFound, issued.Error);
    }

    public static TheoryData<string> WrongInputs =>
    [
        "ほかの得意先の売上",
        "締めの日より後の売上",
        "元の売上を渡していない",
        "商品のコードと名前を渡していない",
        "都度請求に売上が2件",
        "締め請求なのに期間が無い",
        "都度請求なのに期間がある",
        "同じ売上を2回",
        "出し直しの前の請求書の番号が空",
        "出し直しの前の請求書の Id が空",
    ];

    [Theory(DisplayName = "渡し方のまちがい(呼ぶ側のプログラムのまちがい)は、例外にする")]
    [MemberData(nameof(WrongInputs))]
    public void Wrong_inputs_are_programming_errors(string reason)
    {
        var original = ShippedSale();
        var returned = ReturnOf(original, "SA-2701-0003", new DateOnly(2027, 1, 15), (original.Lines[1].Id, 1));
        var third = new DateOnly(2027, 1, 3);
        (InvoiceInput Input, InvoiceSource Source) call = reason switch
        {
            "ほかの得意先の売上" => (ClosingInput() with { Recipient = ClosingRecipient with { CustomerId = Guid.CreateVersion7() } }, Source([original])),
            "締めの日より後の売上" => (ClosingInput() with { Period = ClosingPeriod.Of(DayOfMonth.Of(3).Value, third).Value }, Source([original])),
            "元の売上を渡していない" => (ClosingInput(), Source([returned])),
            "商品のコードと名前を渡していない" => (ClosingInput(), Source([original]) with { Products = new Dictionary<Guid, InvoiceProduct>() }),
            "都度請求に売上が2件" => (PerSaleInput(), Source([original, ShippedSale("SA-2701-0002")])),
            "締め請求なのに期間が無い" => (ClosingInput() with { Period = null }, Source([original])),
            "都度請求なのに期間がある" => (PerSaleInput() with { Period = January20 }, Source([original])),
            "同じ売上を2回" => (ClosingInput(), Source([original, original])),
            "出し直しの前の請求書の番号が空" => (ClosingInput() with { Replaces = new ReplacedInvoice(Guid.CreateVersion7(), " ") }, Source([original])),
            "出し直しの前の請求書の Id が空" => (ClosingInput() with { Replaces = new ReplacedInvoice(Guid.Empty, "IV-2701-0001") }, Source([original])),
            _ => throw new ArgumentOutOfRangeException(nameof(reason)),
        };

        Assert.Throws<ArgumentException>(() => Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0001", call.Input, call.Source));
    }

    [Fact(DisplayName = "取り消すと、中身と番号はそのまま残り、状態が取消になる。入れていた売上には、取り消した印が付く")]
    public void Cancelling_keeps_the_invoice_and_releases_its_sales()
    {
        var (sales, originals) = JanuarySales();
        var invoice = Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0001", ClosingInput(), Source(sales, originals)).Value;
        var cancelledAt = IssuedAt.AddHours(2);

        Assert.True(invoice.Cancel(cancelledAt).IsSuccess);

        Assert.Equal((InvoiceStatus.Cancelled, (DateTimeOffset?)cancelledAt), (invoice.Status, invoice.CancelledAt));
        Assert.Equal("IV-2701-0001", invoice.Number);
        Assert.Equal(9, invoice.Lines.Count);
        Assert.Equal(6_676m, invoice.TotalAmount);
        Assert.Equal(5, invoice.Sales.Count);
        Assert.All(invoice.Sales, link => Assert.True(link.IsCancelled));

        // 2回は取り消せない(取り消した時刻も変わらない)
        Assert.Equal(BillingErrors.AlreadyCancelled, invoice.Cancel(cancelledAt.AddHours(1)).Error);
        Assert.Equal(cancelledAt, invoice.CancelledAt);
    }

    [Fact(DisplayName = "入れた売上は、売上の Id の順で返す(行を写す順の、売上の日・番号の順とは別。Guid の順は、文字の形の順)")]
    public void Sales_are_listed_in_sale_id_order()
    {
        // Id は、売上の番号と逆の順にしておく(行は番号の順に写すので、入れる順は、Id の大きい順になる)。
        // 先頭の4バイトだけが違う Id の組も混ぜる(01000000-… と 00000001-… は、メモリの上のバイトの並びで比べると、順が逆になる)
        var largest = Guid.Parse("01000000-0000-7000-8000-000000000000");
        var middle = Guid.Parse("00000001-0000-7000-8000-000000000000");
        var smallest = Guid.Parse("00000000-0000-7000-8000-000000000002");
        var first = ShippedSale("SA-2701-0001", largest);
        var second = ShippedSale("SA-2701-0002", middle);
        var third = ShippedSale("SA-2701-0003", smallest);

        var invoice = Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0001", ClosingInput(), Source([second, third, first])).Value;

        Assert.Equal(["SA-2701-0001", "SA-2701-0002", "SA-2701-0003"], invoice.Lines.Select(line => line.SaleNumber).Distinct());
        Assert.Equal([smallest, middle, largest], invoice.Sales.Select(sale => sale.SaleId));
        Assert.Equal(
            ["00000000-0000-7000-8000-000000000002", "00000001-0000-7000-8000-000000000000", "01000000-0000-7000-8000-000000000000"],
            invoice.Sales.Select(sale => sale.SaleId.ToString()));

        // 取り消しても、並びは変わらない
        Assert.True(invoice.Cancel(IssuedAt.AddHours(1)).IsSuccess);
        Assert.Equal([smallest, middle, largest], invoice.Sales.Select(sale => sale.SaleId));
    }

    [Fact(DisplayName = "写しは、発行するときに1回だけ付ける(付ける前は空の Id。付け直せない)")]
    public void Copy_is_attached_once()
    {
        var (sales, originals) = JanuarySales();
        var invoice = Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0001", ClosingInput(), Source(sales, originals)).Value;
        var copyId = Guid.CreateVersion7();
        Assert.Equal(Guid.Empty, invoice.CopyDocumentId);

        invoice.AttachCopy(copyId);

        Assert.Equal(copyId, invoice.CopyDocumentId);
        Assert.Throws<InvalidOperationException>(() => invoice.AttachCopy(Guid.CreateVersion7()));
        Assert.Equal(copyId, invoice.CopyDocumentId);
        Assert.Throws<ArgumentException>(
            () => Invoice.Issue(Guid.CreateVersion7(), "IV-2701-0002", ClosingInput(), Source(sales, originals)).Value.AttachCopy(Guid.Empty));
    }

    [Fact(DisplayName = "出し直した請求書は、取り消した前の請求書を指し、その番号を写して持つ(写しに載せる)")]
    public void Reissued_invoice_points_to_the_cancelled_one()
    {
        var replaced = new ReplacedInvoice(Guid.CreateVersion7(), "IV-2701-0001");

        var invoice = Invoice.Issue(
            Guid.CreateVersion7(), "IV-2701-0002", ClosingInput() with { Replaces = replaced }, Source([ShippedSale()])).Value;

        Assert.Equal((replaced.Id, "IV-2701-0001"), (invoice.ReplacesInvoiceId, invoice.ReplacesInvoiceNumber));

        // 取り消しても、前の請求書の番号はそのまま(取り消しのほかは、書き換えない)
        Assert.True(invoice.Cancel(IssuedAt.AddHours(1)).IsSuccess);
        Assert.Equal((replaced.Id, "IV-2701-0001"), (invoice.ReplacesInvoiceId, invoice.ReplacesInvoiceNumber));
    }

    /// <summary>
    /// 1月の売上の見本:1/4 の出荷の売上が2件(SA-2701-0001・0002)、1/15 に 0001 の標準の商品を1個返品(0003)、
    /// 0002 の軽減の商品の単価を 89.50円 → 85円に赤黒で直した、赤(0004)と黒(0005)。
    /// </summary>
    private static (IReadOnlyList<Sale> Sales, IReadOnlyDictionary<Guid, Sale> Originals) JanuarySales()
    {
        var first = ShippedSale("SA-2701-0001");
        var second = ShippedSale("SA-2701-0002");
        var returned = ReturnOf(first, "SA-2701-0003", new DateOnly(2027, 1, 15), (first.Lines[1].Id, 1));
        var (red, black) = Sale.Reverse(
            second,
            [],
            [new SaleCorrectionLineInput(second.Lines[0].Id, 85m)],
            (Guid.CreateVersion7(), "SA-2701-0004"),
            (Guid.CreateVersion7(), "SA-2701-0005"),
            RoundingMode.Floor).Value;

        // 渡す順は、ばらばらにしておく(請求書の中で、売上の日・番号の順に並べ直す)
        return ([returned, black, first, red, second], Originals(first, second));
    }

    private static Sale ReturnOf(Sale original, string number, DateOnly returnedOn, params (Guid LineId, int Quantity)[] lines) =>
        Sale.CreateReturn(
            original,
            [],
            lines.Select(line => new SaleReturnLineInput(line.LineId, line.Quantity)).ToList(),
            returnedOn,
            Guid.CreateVersion7(),
            number,
            RoundingMode.Floor).Value;

    private static Dictionary<Guid, Sale> Originals(params Sale[] sales) => sales.ToDictionary(sale => sale.Id);

    private static InvoiceSource Source(IReadOnlyCollection<Sale> sales, IReadOnlyDictionary<Guid, Sale>? originals = null) =>
        new(sales, originals ?? new Dictionary<Guid, Sale>(), Products, Rates);

    private static InvoiceInput ClosingInput() => new(
        Issuer,
        ClosingRecipient,
        new DateOnly(2027, 1, 20),
        January20,
        new DateOnly(2027, 2, 28),
        RoundingMode.Floor,
        IssuedAt);

    private static InvoiceInput PerSaleInput() => new(
        Issuer,
        ClosingRecipient with { BillingMethod = BillingMethod.PerSale },
        new DateOnly(2027, 1, 13),
        null,
        new DateOnly(2027, 2, 28),
        RoundingMode.Floor,
        IssuedAt);
}
