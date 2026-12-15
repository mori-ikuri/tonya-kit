using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TonyaKit.Application;
using TonyaKit.Application.Documents;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.OrderIntake;
using TonyaKit.Domain;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.Documents;
using TonyaKit.Domain.MasterData;
using TonyaKit.Domain.OrderIntake;
using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.OrderIntake;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 注文書の取り込み(docs/phase-1.md 1-4 の受け入れの線2。docs/04-scenario.md の S01。docs/03-business.md の6「注文書をAIで読む」)。
/// 事務が注文書(PDF か画像)を取り込むと、読み取り役が読み、下書き(得意先の候補・明細の候補・読めなかった所)ができる。
/// 事務が原本を見ながら直して確定すると、1つの作業のまとまりで、受注を作って確定し(在庫を引き当て)、原本を保存した書類にし、
/// 直した所を残し、得意先ごとの呼び名の表に覚える。読み取り役は確定しない。
/// 画面で得意先を選び直したときは、商品の候補を、選び直した得意先の呼び名の表で出し直し、覚えるかどうかも、その候補と比べて決める
/// (画面が見せていた候補と、確定のときに出した候補が違えば、「ぶつかった」)。
/// 読み取り役は、見本の読み取り役に、見本の注文書の答え(アプリに埋め込んだもの)を、このテストで作った中身のハッシュで渡す
/// (本物の見本の PDF と PNG は手順7で作る。そのハッシュに頼らない)。
/// 時計は、日本時間の 2027/01/04 09:00(S01 の日)から始める。得意先A(C0001)の麦茶 2L(P0002)は、得意先ごとの単価 150円。
/// </summary>
public sealed class OrderIntakeTests : IAsyncLifetime
{
    /// <summary>取り込みの日時(日本時間の 2027/01/04 09:00。S01 の日)。</summary>
    private static readonly DateTimeOffset January4Morning = new(2027, 1, 4, 9, 0, 0, TimeSpan.FromHours(9));

    private static readonly DateOnly January4 = new(2027, 1, 4);

    private static readonly DateOnly January5 = new(2027, 1, 5);

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>見本の注文書(得意先A・1/4付)の PDF の代わり。中身の頭は PDF の印。答えは、この中身のハッシュで渡す。</summary>
    private static readonly byte[] OrderPdf = Encoding.UTF8.GetBytes("%PDF-1.7\n見本の注文書(得意先A・2027年1月4日付)の代わり");

    /// <summary>同じ注文書の画像(PNG)の代わり。答えは、PDF と同じ。</summary>
    private static readonly byte[] OrderPng = [.. PngSignature, .. Encoding.UTF8.GetBytes("見本の注文書の画像の代わり")];

    /// <summary>見本ではない画像(答えに無い。ファクスを写した画像のつもり)。</summary>
    private static readonly byte[] UnknownPng = [.. PngSignature, .. Encoding.UTF8.GetBytes("見本ではない注文書の画像")];

    /// <summary>そろえると同じになる品名(全角と半角の違いだけ)の行が2つある注文書の PDF の代わり。答えは、このテストだけで渡す。</summary>
    private static readonly byte[] TwiceNamedPdf = Encoding.UTF8.GetBytes("%PDF-1.7\n同じ品名の行が2つある注文書の代わり");

    /// <summary>得意先が読めず、2行目に読み取り役の候補が無い注文書の PDF の代わり。答えは、このテストだけで渡す。</summary>
    private static readonly byte[] NoCustomerPdf = Encoding.UTF8.GetBytes("%PDF-1.7\n得意先が読めなかった注文書の代わり");

    /// <summary>もう1人の事務(2人が同じ時に確定するときに使う)。</summary>
    private static readonly Actor OtherClerk = new(Guid.CreateVersion7(), "事務2(見本)", [UserRole.Office]);

    /// <summary>確定で変わりうる表(何も変わらないことを確かめるときに、行の版と中身を比べる)。</summary>
    private static readonly string[] Tables =
    [
        "order_document_intakes", "customer_product_aliases", "sales_orders", "sales_order_lines", "shipments", "shipment_lines",
        "stock_levels", "stock_movements", "stored_documents", "stored_document_versions", "audit_logs",
    ];

    private readonly TestApp _app;

    public OrderIntakeTests()
    {
        _app = new TestApp(configureServices: services =>
        {
            // 見本の注文書の答え(アプリに埋め込んだもの)を、このテストの中身のハッシュで渡す
            var answer = SampleOrderDocumentReader.LoadEmbeddedAnswers().Single() with
            {
                Files =
                [
                    new SampleOrderDocumentFile("order-a.pdf", Sha256Hex(OrderPdf)),
                    new SampleOrderDocumentFile("order-a.png", Sha256Hex(OrderPng)),
                ],
            };

            // そろえると同じになる品名の行が2つある注文書の答え(得意先は見本と同じ得意先A。2行とも、読み取り役の候補は P0001)
            var twiceNamed = answer with
            {
                Description = "そろえると同じになる品名の行が2つある注文書",
                Files = [new SampleOrderDocumentFile("order-a-twice-named.pdf", Sha256Hex(TwiceNamedPdf))],
                Lines =
                [
                    new OrderDocumentReadingLine("お茶 2リットル", 1, QuantityUnit.Case, "P0001"),
                    new OrderDocumentReadingLine("お茶\u3000２リットル", 1, QuantityUnit.Case, "P0001"),
                ],
            };

            // 得意先が読めなかった注文書の答え(得意先の候補が無い下書きになる)。2行目は、読み取り役の候補も無い
            var noCustomer = answer with
            {
                Description = "得意先が読めず、2行目に読み取り役の候補が無い注文書",
                Files = [new SampleOrderDocumentFile("order-no-customer.pdf", Sha256Hex(NoCustomerPdf))],
                Customer = null,
                Lines =
                [
                    new OrderDocumentReadingLine("お茶 500ペット", 2, QuantityUnit.Case, "P0001"),
                    new OrderDocumentReadingLine("麦茶 2リットル", 3, QuantityUnit.Case, null),
                ],
            };
            services.Replace(ServiceDescriptor.Singleton<IOrderDocumentReader>(
                new CountingReader(new SampleOrderDocumentReader([answer, twiceNamed, noCustomer]))));

            // 書類のファイルの置き場所は、頼んだときだけ、失敗させたり、読む直前に割り込ませたりできるように包む
            var files = (IFileStore)services.Single(descriptor => descriptor.ServiceType == typeof(IFileStore)).ImplementationInstance!;
            services.Replace(ServiceDescriptor.Singleton<IFileStore>(new FaultyFileStore(files)));
        });
    }

    private OrderIntakeService Intakes => _app.OrderIntakes;

    private CountingReader Reader => (CountingReader)_app.Get<IOrderDocumentReader>();

    private FaultyFileStore Files => (FaultyFileStore)_app.Get<IFileStore>();

    public async Task InitializeAsync()
    {
        _app.Clock.Advance(January4Morning - _app.Clock.GetUtcNow());
        await _app.PrepareDatabaseAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "S01 の形:見本の注文書を取り込むと、見本の読み取り役が下書きを返す(得意先A・8%の商品2つと10%の商品1つ・2行目の候補は P0011)。2行目を P0002 に直して確定すると、受注が確定して在庫が引き当たり、原本が保存した書類になり、直した所が残り、呼び名の表に入る")]
    public async Task S01_read_correct_one_line_and_confirm()
    {
        var customerA = await _app.CustomerIdAsync("C0001");
        var read = await ReadAsync(OrderPdf, "chumon-a.pdf");

        // 取り込み:読み取り済み。ファイルの情報・読み取り役・取り込んだ人と時刻
        var detail = await FindAsync(read.Id);
        Assert.Equal(
            (OrderDocumentIntakeStatus.Read, "chumon-a.pdf", DocumentContentType.Pdf, Sha256Hex(OrderPdf), (long)OrderPdf.Length),
            (detail.Status, detail.FileName, detail.ContentType, detail.Sha256, detail.Size));
        Assert.Equal(("見本の読み取り役", "事務(見本)", January4Morning), (detail.ReaderName, detail.ReadByName, detail.ReadAt));
        Assert.Equal(read.Version, detail.Version);
        Assert.Equal(
            ((string?)null, (DateTimeOffset?)null, (Guid?)null, (string?)null, (Guid?)null),
            (detail.ConfirmedByName, detail.ConfirmedAt, detail.SalesOrderId, detail.SalesOrderNumber, detail.StoredDocumentId));
        Assert.Empty(detail.Amendments);

        // 下書き:得意先の候補は得意先A。明細は、書いてある品名・数量(ケース)・読み取り役の候補。読めなかった所は無い
        var draft = detail.Draft;
        Assert.Equal(new IntakeCustomer(customerA, "C0001", "みなも東町ストア"), draft.Customer);
        Assert.Equal("みなも東町ストア", draft.CustomerWrittenName);
        Assert.Equal((January4, (DateOnly?)January5), (draft.DocumentDate, draft.RequestedDeliveryDate));
        Assert.Equal(
            [
                (1, "お茶 500ペット", (int?)2, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
                (2, "麦茶 2リットル", 3, QuantityUnit.Case, "P0011 ほうじ茶 2L", IntakeProductSource.Reader),
                (3, "缶ビール 350", 1, QuantityUnit.Case, "P0023 ビール 350ml 缶", IntakeProductSource.Reader),
            ],
            DraftLines(draft));
        Assert.Empty(draft.UnreadableParts);

        // 税率の区分は、商品から:8%(軽減)の商品2つと、10%(標準)の商品1つ
        var products = await _app.MasterData.ListProductsAsync();
        Assert.Equal(
            [TaxCategory.Reduced, TaxCategory.Reduced, TaxCategory.Standard],
            draft.Lines.Select(line => products.Single(product => product.Id == line.Product!.Id).TaxCategory));

        // 一覧:得意先は、下書きの候補。受注はまだ無い
        Assert.Equal(
            [(read.Id, January4Morning, "chumon-a.pdf", OrderDocumentIntakeStatus.Read, "みなも東町ストア", (string?)null)],
            await SummariesAsync());

        // 事務が、原本を見ながら2行目の商品を直して確定する
        _app.Clock.Advance(TimeSpan.FromMinutes(5));
        var confirmedAt = January4Morning.AddMinutes(5);
        var confirmed = await ConfirmAsync(await CorrectedAsync(read.Id));

        Assert.Equal("SO-2701-0001", confirmed.SalesOrderNumber);
        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Product, 2, "P0011 ほうじ茶 2L", "P0002 麦茶 2L")],
            confirmed.Amendments);

        // 受注:確定。受注日は確定した日。数量はバラの数(ケース × 入数)。単価は、受注の画面と同じ決まり
        // (得意先ごとの単価があればそれ(得意先Aの麦茶は 150円)、なければ商品の標準の単価)。全部引き当たる
        var order = await _app.SalesOrders.FindAsync(confirmed.SalesOrderId);
        Assert.NotNull(order);
        Assert.Equal(
            ("SO-2701-0001", SalesOrderStatus.Confirmed, customerA, await _app.ShipToIdAsync(customerA), January4, (DateOnly?)January5),
            (order.Number, order.Status, order.CustomerId, order.ShipToId, order.OrderDate, order.RequestedDeliveryDate));
        Assert.Equal(
            [("P0001", 48, 89.50m, 48, 0), ("P0002", 18, 150m, 18, 0), ("P0023", 24, 198m, 24, 0)],
            order.Lines.Select(line => (line.ProductCode, line.Quantity, line.UnitPrice, line.AllocatedQuantity, line.BackorderQuantity)));

        // 画面が出す単価(受注の画面と同じ読み出し)と、確定した受注の単価は同じ
        var unitPrices = await _app.MasterData.GetDefaultUnitPricesAsync(customerA);
        Assert.Equal(order.Lines.Select(line => unitPrices[line.ProductId]), order.Lines.Select(line => line.UnitPrice));

        // 在庫が引き当たり、倉庫の出荷待ちに出る
        Assert.Equal(["P0001:240:48", "P0002:60:18", "P0011:60:0", "P0023:240:24"], await LevelsAsync());
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal(("SO-2701-0001", "みなも東町ストア"), (pending.SalesOrderNumber, pending.CustomerName));
        Assert.Equal([("P0001", 48), ("P0002", 18), ("P0023", 24)], pending.Lines.Select(line => (line.ProductCode, line.Quantity)));

        // 原本:保存した書類(種類は注文書。取引の年月日は注文書の日付。金額は受注の明細の金額の合計(税抜)。取引先は得意先の名前)
        // 4,296円(緑茶 48 × 89.50)+ 2,700円(麦茶 18 × 150)+ 4,752円(ビール 24 × 198)= 11,748円
        var document = await _app.Documents.FindAsync(confirmed.StoredDocumentId);
        Assert.NotNull(document);
        Assert.Equal(StoredDocumentType.OrderDocument, document.DocumentType);
        var version = Assert.Single(document.Versions);
        Assert.Equal(
            (January4, 11_748m, "みなも東町ストア", "chumon-a.pdf", DocumentContentType.Pdf, Sha256Hex(OrderPdf), (long)OrderPdf.Length),
            (version.TransactionDate, version.Amount, version.CounterpartyName, version.FileName, version.ContentType, version.Sha256,
                version.Size));
        Assert.Equal((TestApp.OfficeClerk.UserId, confirmedAt), (version.StoredByUserId, version.StoredAt));

        // 開くと、取り込んだ中身のまま(ハッシュ値が合う)
        var opened = await _app.Documents.OpenAsync(confirmed.StoredDocumentId, 1);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.Equal(OrderPdf, opened.Value.Content);
        Assert.Single(StoredFiles());

        // 取り込み:確定。作った受注・書類・直した所・確定した人と時刻。版が進む。見せた下書きは、取り込んだときのまま
        var after = await FindAsync(read.Id);
        Assert.Equal(
            (OrderDocumentIntakeStatus.Confirmed, "事務(見本)", (DateTimeOffset?)confirmedAt),
            (after.Status, after.ConfirmedByName, after.ConfirmedAt));
        Assert.Equal(
            ((Guid?)confirmed.SalesOrderId, "SO-2701-0001", (Guid?)confirmed.StoredDocumentId),
            (after.SalesOrderId, after.SalesOrderNumber, after.StoredDocumentId));
        Assert.Equal(confirmed.Amendments, after.Amendments);
        Assert.NotEqual(read.Version, after.Version);
        Assert.Equal(DraftLines(draft), DraftLines(after.Draft));

        // 呼び名の表:得意先Aの「麦茶 2リットル」は、P0002
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());

        // 一覧:得意先と、作った受注の番号
        Assert.Equal(
            [(read.Id, January4Morning, "chumon-a.pdf", OrderDocumentIntakeStatus.Confirmed, "みなも東町ストア", (string?)"SO-2701-0001")],
            await SummariesAsync());
    }

    [Fact(DisplayName = "取り込みと確定は、監査の記録に残る:取り込み(作成)・受注(確定)・書類(保存)・呼び名(作成)・取り込み(確定。中身に直した所)。取り込みの番号はファイル名、呼び名の番号は得意先のコード")]
    public async Task Reading_and_confirming_are_audited()
    {
        var read = await ReadAsync(OrderPdf, "chumon-a.pdf");
        Assert.Equal(["OrderDocumentIntake:Create:chumon-a.pdf:事務(見本)"], await AuditAsync());

        var confirmed = await ConfirmAsync(await CorrectedAsync(read.Id));

        Assert.Equal(
            [
                "CustomerProductAlias:Create:C0001:事務(見本)",
                "OrderDocumentIntake:Confirm:chumon-a.pdf:事務(見本)",
                "OrderDocumentIntake:Create:chumon-a.pdf:事務(見本)",
                "SalesOrder:Confirm:SO-2701-0001:事務(見本)",
                "StoredDocument:Store::事務(見本)",
            ],
            await AuditAsync());

        // 取り込み(作成):前は無く、後は読み取り済みの中身(ファイル・読み取り役・見せた下書き)
        var (createdBefore, created) = await AuditJsonAsync("OrderDocumentIntake", "Create");
        Assert.Equal(JsonValueKind.Null, createdBefore.ValueKind);
        Assert.Equal(
            ("Read", "chumon-a.pdf", "application/pdf", Sha256Hex(OrderPdf), "見本の読み取り役"),
            (created.GetProperty("Status").GetString(), created.GetProperty("FileName").GetString(),
                created.GetProperty("ContentType").GetString(), created.GetProperty("Sha256").GetString(),
                created.GetProperty("ReaderName").GetString()));
        Assert.Equal(
            ["P0001", "P0011", "P0023"],
            created.GetProperty("Draft").GetProperty("Lines").EnumerateArray()
                .Select(line => line.GetProperty("Product").GetProperty("Code").GetString()));

        // 取り込み(確定):前は読み取り済み(直した所は無し)。後は確定で、作った受注・書類と、直した所
        var (confirmBefore, confirmAfter) = await AuditJsonAsync("OrderDocumentIntake", "Confirm");
        Assert.Equal(
            ("Read", JsonValueKind.Null),
            (confirmBefore.GetProperty("Status").GetString(), confirmBefore.GetProperty("Amendments").ValueKind));
        Assert.Equal(
            ("Confirmed", confirmed.SalesOrderId.ToString(), confirmed.StoredDocumentId.ToString()),
            (confirmAfter.GetProperty("Status").GetString(), confirmAfter.GetProperty("SalesOrderId").GetString(),
                confirmAfter.GetProperty("StoredDocumentId").GetString()));
        var amendment = Assert.Single(confirmAfter.GetProperty("Amendments").EnumerateArray().ToList());
        Assert.Equal(
            ("Product", 2, "P0011 ほうじ茶 2L", "P0002 麦茶 2L"),
            (amendment.GetProperty("Kind").GetString(), amendment.GetProperty("LineNumber").GetInt32(),
                amendment.GetProperty("Before").GetString(), amendment.GetProperty("After").GetString()));

        // 呼び名(作成):得意先・そろえた書き方・商品
        var (aliasBefore, alias) = await AuditJsonAsync("CustomerProductAlias", "Create");
        Assert.Equal(JsonValueKind.Null, aliasBefore.ValueKind);
        Assert.Equal(
            ((await _app.CustomerIdAsync("C0001")).ToString(), "麦茶 2リットル", (await _app.ProductAsync("P0002")).Id.ToString()),
            (alias.GetProperty("CustomerId").GetString(), alias.GetProperty("WrittenName").GetString(),
                alias.GetProperty("ProductId").GetString()));
    }

    [Fact(DisplayName = "直して確定したあとに、同じ注文書をもう一度取り込むと(PDF でも、同じ中身の PNG でも)、2行目の候補は P0002(出どころ:呼び名の表)。ほかの行は、読み取り役の候補のまま")]
    public async Task Next_draft_uses_the_learned_alias()
    {
        var first = await ReadAsync(OrderPdf);
        await ConfirmAsync(await CorrectedAsync(first.Id));

        _app.Clock.Advance(TimeSpan.FromMinutes(10));
        var again = await FindAsync((await ReadAsync(OrderPdf, "chumon-a-2.pdf")).Id);
        _app.Clock.Advance(TimeSpan.FromMinutes(10));
        var asImage = await FindAsync((await ReadAsync(OrderPng, "chumon-a.png")).Id);

        (int, string, int?, QuantityUnit, string?, IntakeProductSource)[] expected =
        [
            (1, "お茶 500ペット", 2, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
            (2, "麦茶 2リットル", 3, QuantityUnit.Case, "P0002 麦茶 2L", IntakeProductSource.Alias),
            (3, "缶ビール 350", 1, QuantityUnit.Case, "P0023 ビール 350ml 缶", IntakeProductSource.Reader),
        ];
        Assert.Equal(expected, DraftLines(again.Draft));
        Assert.Equal(expected, DraftLines(asImage.Draft));
        Assert.Equal((DocumentContentType.Png, "見本の読み取り役"), (asImage.ContentType, asImage.ReaderName));

        // 一覧は、新しい順
        Assert.Equal(
            [asImage.Id, again.Id, first.Id],
            (await Intakes.ListAsync()).Select(summary => summary.Id));

        // 呼び名の候補のまま確定すれば、直した所は無く、呼び名も変わらない(変更の監査の記録も無い)
        var unchanged = await ConfirmAsync(await AsShownAsync(again));
        Assert.Empty(unchanged.Amendments);
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());
        Assert.DoesNotContain(await AuditAsync(), log => log.StartsWith("CustomerProductAlias:Update", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "呼び名の表の候補を、人がまた直して確定すると、呼び名の商品を変える(監査:変更。前と後の商品。作った時刻はそのまま)。次の下書きからは、変えた商品になる")]
    public async Task Correcting_an_alias_candidate_changes_the_alias()
    {
        var first = await ReadAsync(OrderPdf);
        await ConfirmAsync(await CorrectedAsync(first.Id));
        Assert.Equal(["2027-01-04 09:00|2027-01-04 09:00"], await AliasTimesAsync());

        // 2回目:呼び名の候補(P0002)を、P0011 に直して確定する
        _app.Clock.Advance(TimeSpan.FromDays(1));
        var second = await FindAsync((await ReadAsync(OrderPdf)).Id);
        Assert.Equal(("P0002", IntakeProductSource.Alias), (second.Draft.Lines[1].Product!.Code, second.Draft.Lines[1].ProductSource));
        var roastedTea = await _app.ProductAsync("P0011");
        var confirmed = await ConfirmAsync(WithProduct(await AsShownAsync(second), 2, roastedTea.Id));

        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Product, 2, "P0002 麦茶 2L", "P0011 ほうじ茶 2L")],
            confirmed.Amendments);
        Assert.Equal(["C0001:麦茶 2リットル:P0011"], await AliasesAsync());
        Assert.Equal(["2027-01-04 09:00|2027-01-05 09:00"], await AliasTimesAsync());

        // 監査の記録:呼び名の変更(前は P0002、後は P0011)
        var (before, after) = await AuditJsonAsync("CustomerProductAlias", "Update");
        Assert.Equal(
            ((await _app.ProductAsync("P0002")).Id.ToString(), roastedTea.Id.ToString(), "麦茶 2リットル"),
            (before.GetProperty("ProductId").GetString(), after.GetProperty("ProductId").GetString(),
                after.GetProperty("WrittenName").GetString()));

        // 3回目:変えた商品が、呼び名の表の候補になる
        var third = await FindAsync((await ReadAsync(OrderPdf)).Id);
        Assert.Equal(("P0011", IntakeProductSource.Alias), (third.Draft.Lines[1].Product!.Code, third.Draft.Lines[1].ProductSource));
    }

    [Fact(DisplayName = "得意先を直して確定すると、直した所に得意先が入り、呼び名は確定した得意先に覚える(下書きの得意先には覚えない)。単価は、確定した得意先のもの")]
    public async Task Aliases_are_learned_for_the_confirmed_customer()
    {
        var customerC = await _app.CustomerIdAsync("C0003");
        var read = await FindAsync((await ReadAsync(OrderPdf)).Id);

        var confirmed = await ConfirmAsync(
            await CorrectedAsync(read.Id) with { CustomerId = customerC, ShipToId = await _app.ShipToIdAsync(customerC) });

        Assert.Equal(
            [
                new IntakeAmendment(IntakeAmendmentKind.Customer, null, "C0001 みなも東町ストア", "C0003 みなも西口商店"),
                new IntakeAmendment(IntakeAmendmentKind.Product, 2, "P0011 ほうじ茶 2L", "P0002 麦茶 2L"),
            ],
            confirmed.Amendments);
        Assert.Equal(["C0003:麦茶 2リットル:P0002"], await AliasesAsync());

        // 得意先Cには、麦茶の得意先ごとの単価が無いので、標準の単価(158円)。保存した書類の取引先も、得意先C
        var order = await _app.SalesOrders.FindAsync(confirmed.SalesOrderId);
        Assert.Equal(158m, order!.Lines.Single(line => line.ProductCode == "P0002").UnitPrice);
        Assert.Equal("みなも西口商店", (await _app.Documents.FindAsync(confirmed.StoredDocumentId))!.Latest.CounterpartyName);

        // 次の下書き(得意先の候補は、コードで引いた得意先A)には、得意先Cの呼び名は当てない
        var next = await FindAsync((await ReadAsync(OrderPdf)).Id);
        Assert.Equal(("C0001", "P0011", IntakeProductSource.Reader), (next.Draft.Customer!.Code, next.Draft.Lines[1].Product!.Code, next.Draft.Lines[1].ProductSource));
    }

    [Fact(DisplayName = "得意先を選び直したときの商品の候補は、選び直した得意先の呼び名の表で出す(表に無い書き方は、読み取り役の候補。下書きの得意先の呼び名は当てない)。下書きの得意先に選び戻したときは、見せた下書きの候補のまま。無い取り込み・無い得意先は null。読むだけで、何も変えない")]
    public async Task Candidate_lines_for_a_reselected_customer_use_that_customers_aliases()
    {
        await SeedAliasesAsync();
        var detail = await FindAsync((await ReadAsync(OrderPdf, "chumon-a-3.pdf")).Id);
        var rows = await RowsAsync();

        // 下書き(得意先A):2行目は、得意先Aの呼び名の表から
        Assert.Equal(
            [
                (1, "お茶 500ペット", (int?)2, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
                (2, "麦茶 2リットル", 3, QuantityUnit.Case, "P0002 麦茶 2L", IntakeProductSource.Alias),
                (3, "缶ビール 350", 1, QuantityUnit.Case, "P0023 ビール 350ml 缶", IntakeProductSource.Reader),
            ],
            DraftLines(detail.Draft));

        // 得意先Cに選び直す:1行目は、得意先Cの呼び名の表から。2行目は、得意先Aの呼び名(P0002)ではなく、読み取り役の候補。
        // 行の番号・書き方・数量・単位は、下書きと同じ(保存してある読み取りの結果を、読み戻して当て直している)
        Assert.Equal(
            [
                (1, "お茶 500ペット", (int?)2, QuantityUnit.Case, "P0013 炭酸水 500ml", IntakeProductSource.Alias),
                (2, "麦茶 2リットル", 3, QuantityUnit.Case, "P0011 ほうじ茶 2L", IntakeProductSource.Reader),
                (3, "缶ビール 350", 1, QuantityUnit.Case, "P0023 ビール 350ml 缶", IntakeProductSource.Reader),
            ],
            DraftLines(await CandidatesAsync(detail.Id, "C0003")));

        // 呼び名の表に何も無い得意先Bに選び直す:3行とも、読み取り役の候補
        Assert.Equal(
            [
                (1, "お茶 500ペット", (int?)2, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
                (2, "麦茶 2リットル", 3, QuantityUnit.Case, "P0011 ほうじ茶 2L", IntakeProductSource.Reader),
                (3, "缶ビール 350", 1, QuantityUnit.Case, "P0023 ビール 350ml 缶", IntakeProductSource.Reader),
            ],
            DraftLines(await CandidatesAsync(detail.Id, "C0002")));

        // 下書きの得意先(得意先A)に選び戻す:見せた下書きの候補のまま
        Assert.Equal(DraftLines(detail.Draft), DraftLines(await CandidatesAsync(detail.Id, "C0001")));

        // 無い取り込み・無い得意先は null
        var customerC = await _app.CustomerIdAsync("C0003");
        Assert.Null(await Intakes.ListCandidateLinesAsync(Guid.CreateVersion7(), customerC));
        Assert.Null(await Intakes.ListCandidateLinesAsync(detail.Id, Guid.CreateVersion7()));

        // 読むだけで、何も変えない(取り込みの版も、そのまま)
        Assert.Equal(rows, await RowsAsync());
        Assert.Equal(detail.Version, (await FindAsync(detail.Id)).Version);
    }

    [Fact(DisplayName = "得意先を選び直したあと、出し直した候補のまま(明細を見直さずに)確定しても、前の得意先の候補を、選び直した得意先の呼び名の表に覚えない(呼び名の表は変わらない)。受注には、選び直した得意先で出した候補が入る。直した所には、得意先と、取り込んだときの下書きから変わった商品が残る")]
    public async Task Confirming_the_candidates_shown_after_reselecting_learns_nothing()
    {
        await SeedAliasesAsync();
        var detail = await FindAsync((await ReadAsync(OrderPdf, "chumon-a-3.pdf")).Id);

        // 得意先Cに選び直し、出し直された候補(1行目 P0013・2行目 P0011・3行目 P0023)のまま確定する
        var confirmed = await ConfirmAsync(await ReselectedAsync(detail, "C0003"));

        // 呼び名の表は、仕込みのまま(得意先Aの候補 P0002 を、得意先Cの「麦茶 2リットル」に覚えていない)。監査の記録も、仕込みの作成2件だけ
        Assert.Equal(["C0001:麦茶 2リットル:P0002", "C0003:お茶 500ペット:P0013"], await AliasesAsync());
        Assert.Equal(
            ["CustomerProductAlias:Create:C0001:事務(見本)", "CustomerProductAlias:Create:C0003:事務(見本)"],
            await AliasAuditAsync());

        // 受注は、得意先Cで、得意先Cで出した候補(前の得意先の候補 P0002 は入らない)
        var order = await _app.SalesOrders.FindAsync(confirmed.SalesOrderId);
        Assert.NotNull(order);
        Assert.Equal(await _app.CustomerIdAsync("C0003"), order.CustomerId);
        Assert.Equal(["P0013", "P0011", "P0023"], order.Lines.Select(line => line.ProductCode));

        // 直した所は、取り込んだときの下書き(得意先A)と比べたもの:得意先と、候補が出し直されて変わった商品
        // (人が触っていなくても残る。得意先の直した所が、その理由を示す)
        Assert.Equal(
            [
                new IntakeAmendment(IntakeAmendmentKind.Customer, null, "C0001 みなも東町ストア", "C0003 みなも西口商店"),
                new IntakeAmendment(IntakeAmendmentKind.Product, 1, "P0001 緑茶 500ml", "P0013 炭酸水 500ml"),
                new IntakeAmendment(IntakeAmendmentKind.Product, 2, "P0002 麦茶 2L", "P0011 ほうじ茶 2L"),
            ],
            confirmed.Amendments);
    }

    [Fact(DisplayName = "得意先を選び直したあと、人が直した行は、選び直した得意先の呼び名の表に覚える(表にあれば変え、無ければ作る)。比べる相手は、選び直した得意先で出した候補なので、取り込んだときの下書きの候補と同じ商品に直した行も、覚える。次に、その得意先で出す候補は、覚えた商品になる")]
    public async Task Lines_amended_after_reselecting_are_learned_for_the_new_customer()
    {
        await SeedAliasesAsync();
        var detail = await FindAsync((await ReadAsync(OrderPdf, "chumon-a-3.pdf")).Id);
        var greenTea = await _app.ProductAsync("P0001");
        var barleyTea = await _app.ProductAsync("P0002");

        // 得意先Cに選び直し(候補は、1行目 P0013(呼び名の表)・2行目 P0011(読み取り役))、1行目を P0001、2行目を P0002 に直して確定する
        // (どちらも、取り込んだときの下書き(得意先A)の候補と同じ商品。下書きの候補と比べる作りだと、何も覚えない)
        var confirmed = await ConfirmAsync(
            WithProduct(WithProduct(await ReselectedAsync(detail, "C0003"), 1, greenTea.Id), 2, barleyTea.Id));

        // 得意先Cの呼び名の表:1行目の書き方は商品を変え、2行目の書き方は作る。得意先Aの表は変わらない
        Assert.Equal(
            ["C0001:麦茶 2リットル:P0002", "C0003:お茶 500ペット:P0001", "C0003:麦茶 2リットル:P0002"],
            await AliasesAsync());
        Assert.Equal(
            [
                "CustomerProductAlias:Create:C0001:事務(見本)",
                "CustomerProductAlias:Create:C0003:事務(見本)",
                "CustomerProductAlias:Create:C0003:事務(見本)",
                "CustomerProductAlias:Update:C0003:事務(見本)",
            ],
            await AliasAuditAsync());
        var (before, after) = await AuditJsonAsync("CustomerProductAlias", "Update");
        Assert.Equal(
            ((await _app.ProductAsync("P0013")).Id.ToString(), greenTea.Id.ToString(), "お茶 500ペット"),
            (before.GetProperty("ProductId").GetString(), after.GetProperty("ProductId").GetString(),
                after.GetProperty("WrittenName").GetString()));

        // 直した所は、得意先だけ(商品は、取り込んだときの下書きの候補と同じなので、出ない)
        Assert.Equal(
            [new IntakeAmendment(IntakeAmendmentKind.Customer, null, "C0001 みなも東町ストア", "C0003 みなも西口商店")],
            confirmed.Amendments);

        // 次の取り込みで、得意先Cに選び直すと、覚えた商品が、呼び名の表の候補で出る
        var next = await ReadAsync(OrderPdf, "chumon-a-4.pdf");
        Assert.Equal(
            [("P0001", IntakeProductSource.Alias), ("P0002", IntakeProductSource.Alias), ("P0023", IntakeProductSource.Reader)],
            (await CandidatesAsync(next.Id, "C0003")).Select(line => (line.Product!.Code, line.ProductSource)));
    }

    [Fact(DisplayName = "下書きの得意先のまま確定するときは、これまでどおり、見せた下書きの候補と比べる。取り込んだあとに、その得意先の呼び名の表が変わっていても、候補は見せた下書きのままで、下書きのまま確定すれば、直した所は無く、呼び名も変わらない")]
    public async Task Confirming_for_the_draft_customer_still_compares_with_the_shown_draft()
    {
        // 取り込みを2つ(どちらも、下書きは得意先A。2行目は P0011・読み取り役)。あとの取り込みを直して確定し、得意先Aの呼び名を覚える
        var first = await FindAsync((await ReadAsync(OrderPdf, "chumon-a-1.pdf")).Id);
        var second = await ReadAsync(OrderPdf, "chumon-a-2.pdf");
        await ConfirmAsync(await CorrectedAsync(second.Id));
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());

        // はじめの取り込み:得意先Aの候補は、見せた下書きのまま(いまの呼び名の表を、当て直さない)
        var candidates = await CandidatesAsync(first.Id, "C0001");
        Assert.Equal(DraftLines(first.Draft), DraftLines(candidates));
        Assert.Equal(("P0011", IntakeProductSource.Reader), (candidates[1].Product!.Code, candidates[1].ProductSource));

        // 下書きのまま確定する:見せた候補のままなので、ぶつからず、直した所は無く、呼び名も変わらない
        var confirmed = await ConfirmAsync(await AsShownAsync(first));
        Assert.Empty(confirmed.Amendments);
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());
        Assert.Equal(["CustomerProductAlias:Create:C0001:事務(見本)"], await AliasAuditAsync());
    }

    [Fact(DisplayName = "得意先を選び直して候補を見たあと、確定する前に、ほかの人が、その得意先の同じ書き方を呼び名の表に覚えていたら、画面が見せていた候補と、確定のときに出し直した候補が違うので、番号を採る前に「ぶつかった」になり、何も変わらない(見直していない行を、古い候補で覚えて、ほかの人が覚えた対応を書き戻さない)。候補を取り直して確定すれば通り、受注の番号は続きの番号。手で足した明細の候補は、見ない")]
    public async Task Candidates_changed_since_they_were_shown_conflict_before_a_number_is_taken()
    {
        var mine = await FindAsync((await ReadAsync(OrderPdf, "chumon-mine.pdf")).Id);
        var others = await FindAsync((await ReadAsync(OrderPdf, "chumon-others.pdf")).Id);
        var roastedTea = await _app.ProductAsync("P0011");
        var barleyTea = await _app.ProductAsync("P0002");

        // わたしの画面:得意先Cに選び直す。得意先Cには呼び名が無いので、2行目の候補は、読み取り役の P0011。まだ確定しない
        var shown = await ReselectedAsync(mine, "C0003");
        Assert.Equal((roastedTea.Id, (Guid?)roastedTea.Id), (shown.Lines[1].ProductId, shown.Lines[1].CandidateProductId));

        // その間に、ほかの人が、別の取り込みを、得意先Cに選び直し、2行目を P0002 に直して確定する(得意先Cの「麦茶 2リットル」→ P0002 を覚える)
        var othersConfirmed = await Intakes.ConfirmAsync(WithProduct(await ReselectedAsync(others, "C0003"), 2, barleyTea.Id), OtherClerk);
        Assert.True(othersConfirmed.IsSuccess, othersConfirmed.Error?.Message);
        Assert.Equal("SO-2701-0001", othersConfirmed.Value.SalesOrderNumber);
        Assert.Equal(["C0003:麦茶 2リットル:P0002"], await AliasesAsync());
        var rows = await RowsAsync();

        // わたしが、見ていた候補のまま確定すると、ぶつかった(いま出し直すと、2行目の候補は、呼び名の表の P0002)。何も変わらない
        // (そのまま通すと、見直していない2行目を P0011 で覚え、ほかの人が覚えた P0002 を書き戻す)
        var conflicted = await Intakes.ConfirmAsync(shown, TestApp.OfficeClerk);
        Assert.Equal(ApplicationErrors.Conflict, conflicted.Error);
        Assert.Equal(rows, await RowsAsync());

        // 見せていた候補が無かったことにして送っても(候補が、いまと違う)、ぶつかった
        var withoutCandidate = shown with { Lines = [.. shown.Lines.Select(line => line with { CandidateProductId = null })] };
        Assert.Equal(ApplicationErrors.Conflict, (await Intakes.ConfirmAsync(withoutCandidate, TestApp.OfficeClerk)).Error);
        Assert.Equal(rows, await RowsAsync());

        // 候補を取り直して(画面を読み込み直して、得意先を選び直して)確定すれば通る。2行目は、ほかの人が覚えた P0002 が候補で出て、
        // そのまま確定するので、呼び名は変わらない。断られた分で番号を使っていないので、受注は続きの2番。
        // 手で足した明細(下書きの行を指さない)の候補は、何が入っていても見ない
        var retry = await ReselectedAsync(mine, "C0003");
        Assert.Equal((barleyTea.Id, (Guid?)barleyTea.Id), (retry.Lines[1].ProductId, retry.Lines[1].CandidateProductId));
        var added = new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0017")).Id, 1, QuantityUnit.Case, Guid.CreateVersion7());
        var retried = await ConfirmAsync(retry with { Lines = [.. retry.Lines, added] });
        Assert.Equal("SO-2701-0002", retried.SalesOrderNumber);
        Assert.Equal(["C0003:麦茶 2リットル:P0002"], await AliasesAsync());
        Assert.Equal(["CustomerProductAlias:Create:C0003:事務2(見本)"], await AliasAuditAsync());
    }

    [Fact(DisplayName = "得意先の候補が無い下書き(得意先が読めなかった注文書)で、得意先を選んだときも、その得意先の呼び名の表で候補を出す(表にも読み取り役にも候補が無い行は、候補なしのまま)。出した候補のまま確定すれば、呼び名は変わらない。候補が無かった行は、人が入れた商品を、その得意先の表に覚える")]
    public async Task Customer_chosen_for_a_draft_without_a_candidate_uses_that_customers_aliases()
    {
        // 得意先Aの呼び名(麦茶 2リットル → P0002)を覚えさせてから、得意先が読めなかった注文書を、2つ取り込む
        await ConfirmAsync(await CorrectedAsync((await ReadAsync(OrderPdf)).Id));
        var forA = await FindAsync((await ReadAsync(NoCustomerPdf, "chumon-no-customer-1.pdf")).Id);
        var forC = await FindAsync((await ReadAsync(NoCustomerPdf, "chumon-no-customer-2.pdf")).Id);

        // 下書き:得意先の候補は無い。呼び名の表は当てないので、読み取り役の候補も無い2行目は、候補なし
        (int, string, int?, QuantityUnit, string?, IntakeProductSource)[] draftLines =
        [
            (1, "お茶 500ペット", 2, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
            (2, "麦茶 2リットル", 3, QuantityUnit.Case, null, IntakeProductSource.Reader),
        ];
        Assert.Null(forA.Draft.Customer);
        Assert.Equal(draftLines, DraftLines(forA.Draft));

        // 得意先Aを選ぶ:2行目は、得意先Aの呼び名の表から。その候補のまま確定すれば、呼び名は変わらない。
        // 直した所は、取り込んだときの下書きと比べたもの(得意先と、候補が出て変わった2行目の商品)
        Assert.Equal(
            [
                (1, "お茶 500ペット", (int?)2, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
                (2, "麦茶 2リットル", 3, QuantityUnit.Case, "P0002 麦茶 2L", IntakeProductSource.Alias),
            ],
            DraftLines(await CandidatesAsync(forA.Id, "C0001")));
        var confirmedForA = await ConfirmAsync(await ReselectedAsync(forA, "C0001"));
        Assert.Equal(
            [
                new IntakeAmendment(IntakeAmendmentKind.Customer, null, null, "C0001 みなも東町ストア"),
                new IntakeAmendment(IntakeAmendmentKind.Product, 2, null, "P0002 麦茶 2L"),
            ],
            confirmedForA.Amendments);
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());
        Assert.Equal(["CustomerProductAlias:Create:C0001:事務(見本)"], await AliasAuditAsync());

        // 得意先Cを選ぶ:得意先Cの表にも無いので、2行目は候補なしのまま(画面が送る候補も、無い)。
        // 人が商品(P0011)を入れて確定すると、ぶつからずに通り、得意先Cの表に覚える
        var candidatesForC = await CandidatesAsync(forC.Id, "C0003");
        Assert.Equal(draftLines, DraftLines(candidatesForC));
        var customerC = await _app.CustomerIdAsync("C0003");
        var roastedTea = await _app.ProductAsync("P0011");
        await ConfirmAsync(new OrderIntakeConfirmation(
            forC.Id,
            forC.Version,
            customerC,
            await _app.ShipToIdAsync(customerC),
            forC.Draft.DocumentDate,
            forC.Draft.RequestedDeliveryDate,
            [
                .. candidatesForC.Select(line => new OrderIntakeConfirmationLine(
                    line.LineNumber, line.Product?.Id ?? roastedTea.Id, line.Quantity!.Value, line.Unit, line.Product?.Id)),
            ]));
        Assert.Equal(["C0001:麦茶 2リットル:P0002", "C0003:麦茶 2リットル:P0011"], await AliasesAsync());
    }

    [Fact(DisplayName = "そろえると同じ書き方になる行が2つあって、別々の商品に直して確定すると、呼び名の表には、あとの行の商品で1つだけ入る(監査:作成の1件)")]
    public async Task Later_line_is_learned_when_two_lines_share_a_written_name()
    {
        var read = await FindAsync((await ReadAsync(TwiceNamedPdf, "chumon-twice-named.pdf")).Id);
        Assert.Equal(
            [
                (1, "お茶 2リットル", (int?)1, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
                (2, "お茶\u3000２リットル", 1, QuantityUnit.Case, "P0001 緑茶 500ml", IntakeProductSource.Reader),
            ],
            DraftLines(read.Draft));

        // 1行目を P0002 麦茶 2L、2行目を P0011 ほうじ茶 2L に直して確定する
        var barleyTea = await _app.ProductAsync("P0002");
        var roastedTea = await _app.ProductAsync("P0011");
        await ConfirmAsync(WithProduct(WithProduct(await AsShownAsync(read), 1, barleyTea.Id), 2, roastedTea.Id));

        Assert.Equal(["C0001:お茶 2リットル:P0011"], await AliasesAsync());
        Assert.Equal(1, await CountAsync("audit_logs WHERE target_type = 'CustomerProductAlias'"));
        var (_, created) = await AuditJsonAsync("CustomerProductAlias", "Create");
        Assert.Equal(
            (roastedTea.Id.ToString(), "お茶 2リットル"),
            (created.GetProperty("ProductId").GetString(), created.GetProperty("WrittenName").GetString()));

        // 次の下書きでは、2行とも、覚えた商品(あとの行の商品)が呼び名の表の候補になる
        var next = await FindAsync((await ReadAsync(TwiceNamedPdf, "chumon-twice-named-2.pdf")).Id);
        Assert.Equal(
            [("P0011", IntakeProductSource.Alias), ("P0011", IntakeProductSource.Alias)],
            next.Draft.Lines.Select(line => (line.Product!.Code, line.ProductSource)));
    }

    [Fact(DisplayName = "知らないファイル(見本でない画像)は、「読めませんでした」の下書きになる(得意先も明細も空・注文書の日付は今日)。事務が原本を見ながら手で入れて確定でき、直した所は得意先・日付・足した行。呼び名は覚えない")]
    public async Task Unknown_file_makes_an_unreadable_draft_that_can_be_filled_in()
    {
        var read = await ReadAsync(UnknownPng, "fax-0104.png");

        var detail = await FindAsync(read.Id);
        Assert.Equal((DocumentContentType.Png, "見本の読み取り役"), (detail.ContentType, detail.ReaderName));
        var draft = detail.Draft;
        Assert.Equal(
            ((IntakeCustomer?)null, (string?)null, January4, (DateOnly?)null),
            (draft.Customer, draft.CustomerWrittenName, draft.DocumentDate, draft.RequestedDeliveryDate));
        Assert.Empty(draft.Lines);
        Assert.Equal(["見本の読み取り役では、この書類を読めませんでした。原本を見ながら、手で入力してください。"], draft.UnreadableParts);
        Assert.Equal(
            [(read.Id, January4Morning, "fax-0104.png", OrderDocumentIntakeStatus.Read, (string?)null, (string?)null)],
            await SummariesAsync());

        // 事務が、原本を見ながら、得意先・注文書の日付・明細を手で入れて確定する
        var customerC = await _app.CustomerIdAsync("C0003");
        var confirmed = await ConfirmAsync(new OrderIntakeConfirmation(
            read.Id,
            detail.Version,
            customerC,
            await _app.ShipToIdAsync(customerC),
            new DateOnly(2027, 1, 3),
            null,
            [
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0001")).Id, 1, QuantityUnit.Case, null),
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0023")).Id, 6, QuantityUnit.Piece, null),
            ]));

        Assert.Equal(
            [
                new IntakeAmendment(IntakeAmendmentKind.Customer, null, null, "C0003 みなも西口商店"),
                new IntakeAmendment(IntakeAmendmentKind.DocumentDate, null, "2027/01/04", "2027/01/03"),
                new IntakeAmendment(IntakeAmendmentKind.LineAdded, 1, null, "P0001 緑茶 500ml 1ケース"),
                new IntakeAmendment(IntakeAmendmentKind.LineAdded, 2, null, "P0023 ビール 350ml 缶 6バラ"),
            ],
            confirmed.Amendments);

        // 受注と原本:2,148円(緑茶 24 × 89.50)+ 1,188円(ビール 6 × 198)= 3,336円。取引の年月日は、直した注文書の日付
        var order = await _app.SalesOrders.FindAsync(confirmed.SalesOrderId);
        Assert.NotNull(order);
        Assert.Equal((SalesOrderStatus.Confirmed, customerC), (order.Status, order.CustomerId));
        Assert.Equal([("P0001", 24), ("P0023", 6)], order.Lines.Select(line => (line.ProductCode, line.Quantity)));
        var version = (await _app.Documents.FindAsync(confirmed.StoredDocumentId))!.Latest;
        Assert.Equal(
            (new DateOnly(2027, 1, 3), 3_336m, "みなも西口商店", "fax-0104.png", DocumentContentType.Png, Sha256Hex(UnknownPng)),
            (version.TransactionDate, version.Amount, version.CounterpartyName, version.FileName, version.ContentType, version.Sha256));

        // 下書きの行から来た明細が無いので、呼び名は覚えない
        Assert.Empty(await AliasesAsync());
    }

    [Theory(DisplayName = "原本の保存した書類の金額は、受注の明細ごとに、数量 × 単価の端数を会社の設定の端数処理で丸めた額の合計(税抜)。合計してから丸めない(得意先Aの炭酸水 70.50円 × 3 = 211.5 と、緑茶 89.50円 × 1 = 89.5。丸めずに足すと 301)")]
    [InlineData(RoundingMode.Floor, 300)]
    [InlineData(RoundingMode.HalfUp, 302)]
    [InlineData(RoundingMode.Ceiling, 302)]
    public async Task Stored_document_amount_rounds_each_line_by_the_company_rounding_mode(RoundingMode roundingMode, int expected)
    {
        await ChangeRoundingModeAsync(roundingMode);
        var customerA = await _app.CustomerIdAsync("C0001");
        var detail = await FindAsync((await ReadAsync(UnknownPng, "fax-0104.png")).Id);

        // バラで、端数の出る数を入れて確定する(取り込みの画面では、単位にバラを選んだとき)
        var confirmed = await ConfirmAsync(new OrderIntakeConfirmation(
            detail.Id,
            detail.Version,
            customerA,
            await _app.ShipToIdAsync(customerA),
            January4,
            null,
            [
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0013")).Id, 3, QuantityUnit.Piece, null),
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0001")).Id, 1, QuantityUnit.Piece, null),
            ]));

        var order = await _app.SalesOrders.FindAsync(confirmed.SalesOrderId);
        Assert.Equal(
            [("P0013", 3, 70.50m), ("P0001", 1, 89.50m)],
            order!.Lines.Select(line => (line.ProductCode, line.Quantity, line.UnitPrice)));
        Assert.Equal(expected, (await _app.Documents.FindAsync(confirmed.StoredDocumentId))!.Latest.Amount);
    }

    [Fact(DisplayName = "PDF でも画像(PNG・JPEG)でもないファイル・空のファイル・大きすぎるファイル・名前の無いファイル・名前に使えない文字(NUL・改行・文字の向きを変える文字)があるファイルは、取り込めない。例外にならず、読み取り役に渡さず、何も残さない(取り込み・監査の記録・置き場所のファイル)")]
    public async Task Files_that_are_not_pdf_or_images_are_rejected()
    {
        (string FileName, byte[] Content, Error Expected)[] rejected =
        [
            ("chumon.pdf", Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>注文書</body></html>"), DocumentErrors.UnsupportedContentType),
            ("chumon.gif", Encoding.ASCII.GetBytes("GIF89a 見本ではない画像"), DocumentErrors.UnsupportedContentType),
            ("chumon.txt", Encoding.UTF8.GetBytes("注文書(文字だけ)"), DocumentErrors.UnsupportedContentType),
            ("chumon.pdf", Encoding.ASCII.GetBytes(" %PDF-1.7 頭に空白がある"), DocumentErrors.UnsupportedContentType),
            ("chumon.pdf", [], DocumentErrors.EmptyContent),
            ("chumon.pdf", [.. "%PDF-1.7\n"u8, .. new byte[StoredDocumentVersion.MaxContentLength - 8]], DocumentErrors.ContentTooLarge),
            (" ", OrderPdf, DocumentErrors.FileNameRequired),

            // NUL は DB が受け取らない(保存のところで例外になる)。改行と、文字の向きを変える文字(RLO)は、一覧や監査の記録で、名前を違って見せる
            ($"chumon{(char)0x0000}.pdf", OrderPdf, DocumentErrors.FileNameHasInvalidCharacter),
            ($"chumon{(char)0x000A}.pdf", OrderPdf, DocumentErrors.FileNameHasInvalidCharacter),
            ($"注文書{(char)0x202E}fdp.exe", OrderPdf, DocumentErrors.FileNameHasInvalidCharacter),
        ];

        foreach (var (fileName, content, expected) in rejected)
        {
            var result = await Intakes.ReadAsync(new OrderDocumentUpload(fileName, content), TestApp.OfficeClerk);

            Assert.Equal(expected, result.Error);
        }

        Assert.Equal(0, Reader.Count);
        Assert.Empty(await Intakes.ListAsync());
        Assert.Empty(await AuditAsync());
        Assert.Empty(StoredFiles());

        // JPEG は取り込める(中身の頭のバイトで、種類を決める。ファイル名の拡張子は見ない)
        var jpeg = await ReadAsync([0xFF, 0xD8, 0xFF, 0xE0, .. Encoding.ASCII.GetBytes("JFIF sample")], "chumon.pdf");
        Assert.Equal(DocumentContentType.Jpeg, (await FindAsync(jpeg.Id)).ContentType);
        Assert.Equal(1, Reader.Count);
    }

    [Fact(DisplayName = "同じ取り込みを2回確定すると、2回目は「ぶつかった」(開いたときの版のまま送ったため)。開き直して送っても、もう確定しているので断る。受注・書類・呼び名は1つずつのまま")]
    public async Task Confirming_the_same_intake_twice_is_rejected()
    {
        var read = await ReadAsync(OrderPdf);
        var confirmation = await CorrectedAsync(read.Id);
        var confirmed = await ConfirmAsync(confirmation);
        var rows = await RowsAsync();

        var again = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);
        var reopened = await Intakes.ConfirmAsync(await CorrectedAsync(read.Id), OtherClerk);
        var madeUpVersion = await Intakes.ConfirmAsync(confirmation with { Version = new RowVersion(1) }, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, again.Error);
        Assert.Equal(IntakeErrors.AlreadyConfirmed, reopened.Error);
        Assert.Equal(ApplicationErrors.Conflict, madeUpVersion.Error);
        Assert.Equal(rows, await RowsAsync());
        var intake = await FindAsync(read.Id);
        Assert.Equal(
            (OrderDocumentIntakeStatus.Confirmed, (Guid?)confirmed.SalesOrderId, "事務(見本)"),
            (intake.Status, intake.SalesOrderId, intake.ConfirmedByName));
    }

    [Fact(DisplayName = "2人が同じ取り込みを同時に確定すると、あとから保存した人は「ぶつかった」になる。受注・書類・呼び名・取り込みの確定は、先に保存した人のものだけが残る")]
    public async Task Concurrent_confirmations_of_the_same_intake_conflict()
    {
        var read = await ReadAsync(OrderPdf);
        var confirmation = await CorrectedAsync(read.Id);
        OrderIntakeConfirmed? other = null;

        // 読み出しと受注の用意を終えて保存する直前に、ほかの人が、同じ画面の中身で確定する
        _app.Interruptions.BeforeNextSave(async () =>
        {
            var result = await Intakes.ConfirmAsync(confirmation, OtherClerk);
            Assert.True(result.IsSuccess, result.Error?.Message);
            other = result.Value;
        });

        var mine = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);

        // 先に保存した人の確定だけが残る(あとの人が採った番号 SO-2701-0001 は、欠番になる。docs/05 §7)
        Assert.Equal(ApplicationErrors.Conflict, mine.Error);
        Assert.NotNull(other);
        Assert.Equal("SO-2701-0002", other.SalesOrderNumber);
        Assert.Equal(["SO-2701-0002"], (await _app.SalesOrders.ListAsync()).Select(order => order.Number));
        var intake = await FindAsync(read.Id);
        Assert.Equal(
            (OrderDocumentIntakeStatus.Confirmed, (Guid?)other.SalesOrderId, (Guid?)other.StoredDocumentId, "事務2(見本)"),
            (intake.Status, intake.SalesOrderId, intake.StoredDocumentId, intake.ConfirmedByName));
        Assert.Equal(1, await CountAsync("stored_documents"));
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());
        Assert.Equal(["P0001:240:48", "P0002:60:18", "P0011:60:0", "P0023:240:24"], await LevelsAsync());
        Assert.Equal(
            ["OrderDocumentIntake:Confirm:chumon-a.pdf:事務2(見本)"],
            (await AuditAsync()).Where(log => log.StartsWith("OrderDocumentIntake:Confirm", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "別々の取り込みで、2人が同時に、同じ得意先の同じ書き方を呼び名の表に覚えようとすると、あとから保存した人は「ぶつかった」になり(呼び名の表の一意の索引)、その人の受注・引当・書類・取り込みの確定は残らない。開き直せば確定でき、呼び名は、その人の選んだ商品に変わる")]
    public async Task Concurrent_learning_of_the_same_alias_conflicts()
    {
        var mine = await ReadAsync(OrderPdf, "chumon-mine.pdf");
        var others = await ReadAsync(OrderPdf, "chumon-others.pdf");

        // 2人とも、2行目だけを残して確定する。2行目の商品は、2人で別々にする
        // (受注の在庫の行が重ならないので、2人の確定がぶつかるのは、呼び名の表の同じ書き方だけになる)
        var myConfirmation = OnlySecondLine(await CorrectedAsync(mine.Id));
        var sparklingWater = await _app.ProductAsync("P0013");
        var othersConfirmation = OnlySecondLine(WithProduct(await AsShownAsync(await FindAsync(others.Id)), 2, sparklingWater.Id));

        _app.Interruptions.BeforeNextSave(async () =>
        {
            var result = await Intakes.ConfirmAsync(othersConfirmation, OtherClerk);
            Assert.True(result.IsSuccess, result.Error?.Message);
        });

        var conflicted = await Intakes.ConfirmAsync(myConfirmation, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, conflicted.Error);
        var mineAfter = await FindAsync(mine.Id);
        Assert.Equal((OrderDocumentIntakeStatus.Read, mine.Version), (mineAfter.Status, mineAfter.Version));
        Assert.Equal(["SO-2701-0002"], (await _app.SalesOrders.ListAsync()).Select(order => order.Number));
        Assert.Equal(1, await CountAsync("stored_documents"));
        Assert.Equal(["C0001:麦茶 2リットル:P0013"], await AliasesAsync());
        Assert.Equal(["P0001:240:0", "P0002:60:0", "P0011:60:0", "P0023:240:0"], await LevelsAsync());

        // 開き直して確定すれば通る。呼び名は、自分の選んだ商品に変わる(変更として、監査の記録に残る)
        var retried = await ConfirmAsync(OnlySecondLine(await CorrectedAsync(mine.Id)));
        Assert.Equal("SO-2701-0003", retried.SalesOrderNumber);
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());
        Assert.Equal(
            ["CustomerProductAlias:Create:C0001:事務2(見本)", "CustomerProductAlias:Update:C0001:事務(見本)"],
            (await AuditAsync()).Where(log => log.StartsWith("CustomerProductAlias", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "確定の中身が決まりに反すれば(納品先が無い・ほかの得意先の納品先・数量が0・商品が無い・明細が無い・受注日より前の納期・注文書の日付が無い・下書きに無い行・得意先が無い)、何も変わらない(受注・引当・書類・呼び名・取り込み・監査の記録)。番号も進まず、直せば確定できる")]
    public async Task Invalid_confirmations_change_nothing()
    {
        var read = await ReadAsync(OrderPdf);
        var valid = await CorrectedAsync(read.Id);
        var customerC = await _app.CustomerIdAsync("C0003");
        var rows = await RowsAsync();

        (OrderIntakeConfirmation Confirmation, Error Expected)[] invalid =
        [
            (valid with { ShipToId = null }, SalesErrors.ShipToRequired),
            (valid with { ShipToId = await _app.ShipToIdAsync(customerC) }, SalesErrors.ShipToNotOfCustomer),
            (valid with { ShipToId = Guid.CreateVersion7() }, ApplicationErrors.ShipToNotFound),
            (WithQuantity(valid, 1, 0), SalesErrors.InvalidQuantity),
            (WithProduct(valid, 3, Guid.CreateVersion7()), ApplicationErrors.ProductNotFound),
            (WithProduct(valid, 3, Guid.Empty), SalesErrors.ProductRequired),
            (valid with { Lines = [] }, SalesErrors.NoLines),
            (valid with { RequestedDeliveryDate = new DateOnly(2027, 1, 3) }, SalesErrors.RequestedDeliveryDateBeforeOrderDate),
            (valid with { DocumentDate = default }, IntakeErrors.DocumentDateRequired),
            (valid with { Lines = [.. valid.Lines, valid.Lines[0] with { DraftLineNumber = 4 }] }, IntakeErrors.DraftLineNotFound),
            (valid with { Lines = [.. valid.Lines, valid.Lines[0]] }, IntakeErrors.DraftLineNotFound),
            (valid with { CustomerId = Guid.CreateVersion7() }, ApplicationErrors.CustomerNotFound),
            (valid with { CustomerId = Guid.Empty }, SalesErrors.CustomerRequired),
            (valid with { IntakeId = Guid.CreateVersion7() }, ApplicationErrors.OrderIntakeNotFound),
        ];

        foreach (var (confirmation, expected) in invalid)
        {
            var result = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);

            Assert.Equal(expected, result.Error);
            Assert.Equal(rows, await RowsAsync());
        }

        // 取り込みは読み取り済みのまま(版も同じ)なので、直して送れば確定でき、受注の番号は1から
        var confirmed = await ConfirmAsync(valid);
        Assert.Equal("SO-2701-0001", confirmed.SalesOrderNumber);
    }

    [Fact(DisplayName = "確定の中身の、明細の金額(数量 × 単価)か、その合計が、上限(12桁。999,999,999,999円)を超えると、受注の決まりとして、番号を採る前に断る(番号を採ったあとに、保存した書類の決まりで断るのではない)。何も変わらず(受注・引当・出荷・書類・呼び名・取り込み・監査の記録)、直せば確定でき、受注の番号も出荷の番号も1番から")]
    public async Task Confirmations_over_the_amount_limit_are_rejected_before_numbers_are_taken()
    {
        var read = await ReadAsync(OrderPdf);
        var valid = await CorrectedAsync(read.Id);
        var rice = await _app.ProductAsync("P0016");
        var rows = await RowsAsync();

        // 3行目の商品を、白米 5kg(3,280円・入数1。得意先Aに、得意先ごとの単価は無い)に直して、数量をけた外れにする
        OrderIntakeConfirmation[] tooLarge =
        [
            // 1行で超える:304,878,049 × 3,280円 = 1,000,000,000,720円
            WithQuantity(WithProduct(valid, 3, rice.Id), 3, 304_878_049),

            // 合計で超える:304,878,048 × 3,280円 = 999,999,997,440円(この行は上限の内)に、
            // ほかの2行(緑茶 4,296円 + 麦茶 2,700円)を足すと 1,000,000,004,436円
            WithQuantity(WithProduct(valid, 3, rice.Id), 3, 304_878_048),
        ];

        foreach (var confirmation in tooLarge)
        {
            var result = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);

            Assert.Equal(SalesErrors.AmountTooLarge, result.Error);
            Assert.Equal(rows, await RowsAsync());
        }

        // 取り込みは読み取り済みのまま(版も同じ)なので、直して送れば確定できる。
        // 断られた分で番号を使っていないので、受注も出荷も1番になる
        var confirmed = await ConfirmAsync(valid);
        Assert.Equal("SO-2701-0001", confirmed.SalesOrderNumber);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal(("SH-2701-0001", "SO-2701-0001"), (pending.Number, pending.SalesOrderNumber));
    }

    [Fact(DisplayName = "上限ちょうど(999,999,999,999円)の取り込みは確定でき、原本の保存した書類の金額も同じ額になる。端数処理を切り上げにすると、同じ中身が上限を1円超えるので、受注の決まりとして、番号を採る前に断る(受注の金額の確かめと、原本の金額は、同じ式・同じ端数処理)")]
    public async Task Confirmation_at_the_amount_limit_stores_the_same_amount()
    {
        // 合計は、切り捨てなら 999,999,999,999円(上限ちょうど)、切り上げなら 1,000,000,000,000円(上限を1円超える)
        var confirmation = await ReadAtTheAmountLimitAsync();

        // 切り上げ:受注の決まりで断り、何も変わらない(原本の金額を出すところまで進んで、保存した書類の決まりで断るのではない)
        await ChangeRoundingModeAsync(RoundingMode.Ceiling);
        var rows = await RowsAsync();
        var rejected = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);
        Assert.Equal(SalesErrors.AmountTooLarge, rejected.Error);
        Assert.Equal(rows, await RowsAsync());

        // 切り捨て(見本の会社の設定)に戻す:確定でき、原本の金額は、上限ちょうど。断られた分で番号を使っていないので、受注は1番
        await ChangeRoundingModeAsync(RoundingMode.Floor);
        var confirmed = await ConfirmAsync(confirmation);
        Assert.Equal("SO-2701-0001", confirmed.SalesOrderNumber);
        Assert.Equal(999_999_999_999m, (await _app.Documents.FindAsync(confirmed.StoredDocumentId))!.Latest.Amount);
    }

    [Fact(DisplayName = "確定の途中で、管理者が端数処理を変えても、受注の金額の確かめと、原本の金額は、どちらも、確定が読み始めたときの端数処理で出す(確かめた額と、原本の金額がずれない)。切り上げで読み始めた確定(上限を1円超える)は、確かめの前に切り捨てに変わっても、受注の決まりとして、番号を採る前に断る。切り捨てで読み始めた確定(上限ちょうど)は、確かめのあとに切り上げに変わっても、確定でき、原本の金額は上限ちょうど")]
    public async Task Rounding_mode_changed_during_a_confirmation_does_not_split_the_amount_check_from_the_stored_amount()
    {
        // 合計は、切り捨てなら 999,999,999,999円(上限ちょうど)、切り上げなら 1,000,000,000,000円(上限を1円超える)
        var confirmation = await ReadAtTheAmountLimitAsync();

        // 切り上げで読み始めた確定:取り込みを読んだあと・受注の金額を確かめる前(原本のファイルを読むところ)に、切り捨てに変わる。
        // 確かめは、読み始めたときの切り上げでするので、受注の決まりとして、番号を採る前に断る
        // (確かめだけを、変わったあとの切り捨てですると、通って番号を採ったあとに、切り上げで出した原本の金額が、保存した書類の決まりで断られる)
        await ChangeRoundingModeAsync(RoundingMode.Ceiling);
        Files.BeforeNextRead(() => ChangeRoundingModeAsync(RoundingMode.Floor));
        var rejected = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);
        Assert.Equal(SalesErrors.AmountTooLarge, rejected.Error);
        Assert.Equal(RoundingMode.Floor, await RoundingModeAsync());

        // 切り捨てで読み始めた確定:金額を確かめたあと・原本の金額を出す前(引当に使う在庫を読むところ)に、切り上げに変わる。
        // 原本の金額も、読み始めたときの切り捨てで出すので、確定でき、原本の金額は、上限ちょうど
        // (番号を採ったあとに、保存した書類の決まりで断られない)。断られた分で番号を使っていないので、受注も出荷も1番になる
        _app.Interruptions.BeforeNextAllocatableStockRead(() => ChangeRoundingModeAsync(RoundingMode.Ceiling));
        var confirmed = await ConfirmAsync(confirmation);
        Assert.Equal(RoundingMode.Ceiling, await RoundingModeAsync());
        Assert.Equal("SO-2701-0001", confirmed.SalesOrderNumber);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal(("SH-2701-0001", "SO-2701-0001"), (pending.Number, pending.SalesOrderNumber));
        Assert.Equal(999_999_999_999m, (await _app.Documents.FindAsync(confirmed.StoredDocumentId))!.Latest.Amount);
    }

    [Fact(DisplayName = "確定の途中(受注を作って在庫を引き当てたあと、原本を置くところ)で失敗しても、受注・引当・出荷・書類・呼び名・取り込み・監査の記録のどれも残らない(1つの作業のまとまり)。もう一度確定すれば通る")]
    public async Task Failure_after_the_order_is_made_leaves_nothing()
    {
        var read = await ReadAsync(OrderPdf);
        var confirmation = await CorrectedAsync(read.Id);
        var rows = await RowsAsync();

        Files.FailNextSave();
        await Assert.ThrowsAsync<IOException>(() => Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk));

        Assert.Equal(rows, await RowsAsync());
        Assert.Equal(OrderDocumentIntakeStatus.Read, (await FindAsync(read.Id)).Status);

        // 失敗した確定が採った番号(SO-2701-0001)は、欠番になる(docs/05 §7)
        var confirmed = await ConfirmAsync(confirmation);
        Assert.Equal("SO-2701-0002", confirmed.SalesOrderNumber);
        Assert.Equal(["C0001:麦茶 2リットル:P0002"], await AliasesAsync());
    }

    [Fact(DisplayName = "取り込んだ原本は、取り込みから開ける(ファイル名・中身の種類・中身。ハッシュ値を確かめてから返す)。置き場所で書き換えられていたり、無くなっていたりしたら、開けず、確定もしない(受注を作らない)")]
    public async Task Original_file_is_checked_when_opened_and_confirmed()
    {
        var read = await ReadAsync(OrderPng, "chumon-a.png");

        var opened = await Intakes.OpenFileAsync(read.Id);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.Equal(("chumon-a.png", DocumentContentType.Png), (opened.Value.FileName, opened.Value.ContentType));
        Assert.Equal(OrderPng, opened.Value.Content);
        Assert.Equal(ApplicationErrors.OrderIntakeNotFound, (await Intakes.OpenFileAsync(Guid.CreateVersion7())).Error);

        var path = Assert.Single(StoredFiles());
        var rows = await RowsAsync();
        var confirmation = await CorrectedAsync(read.Id);

        byte[] tampered = [.. PngSignature, .. Encoding.UTF8.GetBytes("書き換えた画像")];
        await File.WriteAllBytesAsync(path, tampered);
        Assert.Equal(ApplicationErrors.StoredFileChanged, (await Intakes.OpenFileAsync(read.Id)).Error);
        Assert.Equal(ApplicationErrors.StoredFileChanged, (await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk)).Error);

        File.Delete(path);
        Assert.Equal(ApplicationErrors.StoredFileMissing, (await Intakes.OpenFileAsync(read.Id)).Error);
        Assert.Equal(ApplicationErrors.StoredFileMissing, (await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk)).Error);

        Assert.Equal(rows, await RowsAsync());
    }

    [Fact(DisplayName = "取り込みの監査の記録の番号は、ファイル名。番号の長さ(50文字)を超えるファイル名は、頭の49文字に「…」を付ける(対になった文字の途中では切らない)")]
    public async Task Audit_number_of_an_intake_is_its_file_name()
    {
        var exactly50 = new string('a', 46) + ".pdf";
        var long60 = new string('b', 56) + ".pdf";
        var pairAtTheCut = new string('c', 48) + "\U00020BB7" + "dd.pdf";

        await ReadAsync(OrderPdf, exactly50);
        await ReadAsync(OrderPdf, long60);
        await ReadAsync(OrderPdf, pairAtTheCut);

        Assert.Equal(
            [
                exactly50,
                new string('b', 49) + "…",
                new string('c', 48) + "…",
            ],
            await _app.QueryStringsAsync(
                "SELECT target_number FROM audit_logs WHERE target_type = 'OrderDocumentIntake' ORDER BY length(target_number) DESC, target_number"));

        // ファイル名は、そのまま持つ
        Assert.Contains(pairAtTheCut, (await Intakes.ListAsync()).Select(summary => summary.FileName));
    }

    [Fact(DisplayName = "無い取り込みは、読み出すと null、確定すると「見つかりません」")]
    public async Task Missing_intake_is_not_found()
    {
        Assert.Null(await Intakes.FindAsync(Guid.CreateVersion7()));

        var result = await Intakes.ConfirmAsync(
            new OrderIntakeConfirmation(Guid.CreateVersion7(), new RowVersion(1), Guid.CreateVersion7(), null, January4, null, []),
            TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.OrderIntakeNotFound, result.Error);
    }

    private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    /// <summary>下書きの明細を「行の番号・書き方・数量・単位・商品(コードと名前)・出どころ」で並べる。</summary>
    private static List<(int, string, int?, QuantityUnit, string?, IntakeProductSource)> DraftLines(IntakeDraft draft) =>
        DraftLines(draft.Lines);

    /// <summary>下書きの明細(見せた下書きのものか、得意先を選び直して出し直したもの)を、同じ形で並べる。</summary>
    private static List<(int, string, int?, QuantityUnit, string?, IntakeProductSource)> DraftLines(IReadOnlyList<IntakeDraftLine> lines) =>
        lines
            .Select(line => (
                line.LineNumber,
                line.WrittenName,
                line.Quantity,
                line.Unit,
                line.Product is null ? null : $"{line.Product.Code} {line.Product.Name}",
                line.ProductSource))
            .ToList();

    private static OrderIntakeConfirmation WithProduct(OrderIntakeConfirmation confirmation, int draftLineNumber, Guid productId) =>
        confirmation with
        {
            Lines = confirmation.Lines
                .Select(line => line.DraftLineNumber == draftLineNumber ? line with { ProductId = productId } : line)
                .ToList(),
        };

    /// <summary>下書きの2行目だけを残す(1行目と3行目を消す)。</summary>
    private static OrderIntakeConfirmation OnlySecondLine(OrderIntakeConfirmation confirmation) =>
        confirmation with { Lines = confirmation.Lines.Where(line => line.DraftLineNumber == 2).ToList() };

    private static OrderIntakeConfirmation WithQuantity(OrderIntakeConfirmation confirmation, int draftLineNumber, int quantity) =>
        confirmation with
        {
            Lines = confirmation.Lines
                .Select(line => line.DraftLineNumber == draftLineNumber ? line with { Quantity = quantity } : line)
                .ToList(),
        };

    /// <summary>事務の画面で、注文書を選んで取り込むのと同じことをする。失敗したら、テストを失敗させる。</summary>
    private async Task<OrderIntakeSaved> ReadAsync(byte[] content, string fileName = "chumon-a.pdf")
    {
        var read = await Intakes.ReadAsync(new OrderDocumentUpload(fileName, content), TestApp.OfficeClerk);
        Assert.True(read.IsSuccess, read.Error?.Message);
        return read.Value;
    }

    private async Task<OrderIntakeDetail> FindAsync(Guid id)
    {
        var detail = await Intakes.FindAsync(id);
        Assert.NotNull(detail);
        return detail;
    }

    /// <summary>
    /// 取り込みの画面を開いて、下書きのまま確定するときの入力(得意先の候補・そのはじめの納品先・日付・明細の候補と数量・開いたときの版)。
    /// 明細には、画面と同じく、その行に見せていた候補(下書きの候補)も付ける。
    /// </summary>
    private Task<OrderIntakeConfirmation> AsShownAsync(OrderIntakeDetail detail) =>
        ConfirmationOfAsync(
            detail,
            detail.Draft.Customer?.Id ?? throw new InvalidOperationException("下書きに、得意先の候補がありません。"),
            detail.Draft.Lines);

    /// <summary>
    /// 取り込みの画面で、得意先を選び直し、出し直された候補のまま(明細を見直さずに)確定するときの入力:
    /// 選び直した得意先・そのはじめの納品先・その得意先で出した候補(画面が読むのと同じ口 <see cref="OrderIntakeService.ListCandidateLinesAsync"/>)。
    /// 下書きに得意先の候補が無い取り込みで、得意先を選んだときも、同じ。
    /// </summary>
    private async Task<OrderIntakeConfirmation> ReselectedAsync(OrderIntakeDetail detail, string customerCode) =>
        await ConfirmationOfAsync(detail, await _app.CustomerIdAsync(customerCode), await CandidatesAsync(detail.Id, customerCode));

    /// <summary>
    /// 取り込みの画面が、得意先を選び直したときに読む、商品の候補(その得意先で出した、下書きの明細)。無ければ、テストを失敗させる。
    /// </summary>
    private async Task<IReadOnlyList<IntakeDraftLine>> CandidatesAsync(Guid intakeId, string customerCode)
    {
        var candidates = await Intakes.ListCandidateLinesAsync(intakeId, await _app.CustomerIdAsync(customerCode));
        Assert.NotNull(candidates);
        return candidates;
    }

    /// <summary>
    /// 呼び名の表に、確定の道で、2つ覚えさせる(見本データに、呼び名は無い)。
    /// 得意先C(C0003)の「お茶 500ペット」→ P0013 炭酸水 500ml:見本の注文書を取り込み、得意先Cに選び直し、1行目を直して確定する。
    /// 得意先A(C0001)の「麦茶 2リットル」→ P0002 麦茶 2L:見本の注文書を取り込み、2行目を直して確定する(S01 の形)。
    /// このあとに取り込む見本の注文書の下書き(得意先A)は、1行目 P0001(読み取り役)・2行目 P0002(呼び名の表)・3行目 P0023(読み取り役)。
    /// 受注の番号は、2番まで使う。
    /// </summary>
    private async Task SeedAliasesAsync()
    {
        var forC = await FindAsync((await ReadAsync(OrderPdf, "chumon-seed-c.pdf")).Id);
        await ConfirmAsync(WithProduct(await ReselectedAsync(forC, "C0003"), 1, (await _app.ProductAsync("P0013")).Id));
        var forA = await ReadAsync(OrderPdf, "chumon-seed-a.pdf");
        await ConfirmAsync(await CorrectedAsync(forA.Id));
        Assert.Equal(["C0001:麦茶 2リットル:P0002", "C0003:お茶 500ペット:P0013"], await AliasesAsync());
    }

    /// <summary>
    /// 画面に出ている候補のまま確定するときの入力:その得意先・そのはじめの納品先・下書きの日付・候補の明細(商品は候補のまま。
    /// 見せていた候補も、同じもの)・開いたときの版。人が商品を直した形は、これに <see cref="WithProduct"/> を重ねる(見せていた候補は、そのまま残る)。
    /// </summary>
    private async Task<OrderIntakeConfirmation> ConfirmationOfAsync(
        OrderIntakeDetail detail, Guid customerId, IReadOnlyList<IntakeDraftLine> candidates) =>
        new(
            detail.Id,
            detail.Version,
            customerId,
            await _app.ShipToIdAsync(customerId),
            detail.Draft.DocumentDate,
            detail.Draft.RequestedDeliveryDate,
            candidates
                .Select(line => new OrderIntakeConfirmationLine(
                    line.LineNumber,
                    line.Product?.Id ?? throw new InvalidOperationException("下書きの明細に、商品の候補がありません。"),
                    line.Quantity ?? throw new InvalidOperationException("下書きの明細に、数量がありません。"),
                    line.Unit,
                    line.Product.Id))
                .ToList());

    /// <summary>S01 の形:取り込みの画面を開き、2行目の商品を P0002 麦茶 2L に直して確定するときの入力。</summary>
    private async Task<OrderIntakeConfirmation> CorrectedAsync(Guid intakeId) =>
        WithProduct(await AsShownAsync(await FindAsync(intakeId)), 2, (await _app.ProductAsync("P0002")).Id);

    /// <summary>
    /// 見本ではない注文書を取り込み、金額の合計が、上限(999,999,999,999円)の1円の境目に来る確定の入力を作る(得意先A。バラで入れる)。
    /// 白米 5kg 3,280円 × 304,878,047 = 999,999,994,160円、緑茶 89.50円 × 21 = 1,879.5円(切り捨てで 1,879円・切り上げで 1,880円)、
    /// ビール 198円 × 20 = 3,960円。合計は、切り捨てなら 999,999,999,999円(上限ちょうど)、切り上げなら 1,000,000,000,000円(上限を1円超える)。
    /// </summary>
    private async Task<OrderIntakeConfirmation> ReadAtTheAmountLimitAsync()
    {
        var customerA = await _app.CustomerIdAsync("C0001");
        var detail = await FindAsync((await ReadAsync(UnknownPng, "fax-0104.png")).Id);
        return new OrderIntakeConfirmation(
            detail.Id,
            detail.Version,
            customerA,
            await _app.ShipToIdAsync(customerA),
            January4,
            null,
            [
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0016")).Id, 304_878_047, QuantityUnit.Piece, null),
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0001")).Id, 21, QuantityUnit.Piece, null),
                new OrderIntakeConfirmationLine(null, (await _app.ProductAsync("P0023")).Id, 20, QuantityUnit.Piece, null),
            ]);
    }

    /// <summary>会社の設定の端数処理を、管理者が「会社の設定」の画面で変えたのと同じように変える。</summary>
    private async Task ChangeRoundingModeAsync(RoundingMode roundingMode)
    {
        var settings = _app.Get<CompanySettingsService>();
        var current = await settings.FindAsync();
        Assert.NotNull(current);
        var saved = await settings.SaveAsync(
            new CompanySettingsUpdate(
                current.Version, current.CompanyName, current.Address, current.Phone, current.RegistrationNumber, roundingMode),
            CompanySettingsTests.Admin);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    /// <summary>会社の設定の、いまの端数処理(割り込ませた変更が、動いたことを確かめるときに使う)。</summary>
    private async Task<RoundingMode> RoundingModeAsync() => (await _app.Get<CompanySettingsService>().FindAsync())!.RoundingMode;

    private async Task<OrderIntakeConfirmed> ConfirmAsync(OrderIntakeConfirmation confirmation)
    {
        var confirmed = await Intakes.ConfirmAsync(confirmation, TestApp.OfficeClerk);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        return confirmed.Value;
    }

    /// <summary>取り込みの一覧(Id・取り込んだ時刻・ファイル名・状態・得意先・受注の番号)。</summary>
    private async Task<List<(Guid, DateTimeOffset, string, OrderDocumentIntakeStatus, string?, string?)>> SummariesAsync() =>
        (await Intakes.ListAsync())
            .Select(summary => (summary.Id, summary.ReadAt, summary.FileName, summary.Status, summary.CustomerName, summary.SalesOrderNumber))
            .ToList();

    /// <summary>呼び名の表(「得意先のコード:書き方:商品のコード」の順)。</summary>
    private Task<List<string>> AliasesAsync() => _app.QueryStringsAsync(
        """
        SELECT c.code || ':' || a.written_name || ':' || p.code
        FROM customer_product_aliases a
        JOIN customers c ON c.id = a.customer_id
        JOIN products p ON p.id = a.product_id
        ORDER BY c.code, a.written_name
        """);

    /// <summary>呼び名の表の、作った時刻と変えた時刻(日本時間。「作った時刻|変えた時刻」)。</summary>
    private Task<List<string>> AliasTimesAsync() => _app.QueryStringsAsync(
        """
        SELECT to_char(created_at AT TIME ZONE 'Asia/Tokyo', 'YYYY-MM-DD HH24:MI')
            || '|' || to_char(updated_at AT TIME ZONE 'Asia/Tokyo', 'YYYY-MM-DD HH24:MI')
        FROM customer_product_aliases
        """);

    /// <summary>監査の記録(「対象の種類:操作:対象の番号:だれが」の、文字の順)。</summary>
    private async Task<List<string>> AuditAsync() =>
        (await _app.QueryStringsAsync(
            "SELECT target_type || ':' || action || ':' || coalesce(target_number, '') || ':' || actor_name FROM audit_logs"))
        .Order(StringComparer.Ordinal)
        .ToList();

    /// <summary>呼び名の表の監査の記録(「対象の種類:操作:対象の番号(得意先のコード):だれが」の、文字の順)。</summary>
    private async Task<List<string>> AliasAuditAsync() =>
        (await AuditAsync()).Where(log => log.StartsWith("CustomerProductAlias:", StringComparison.Ordinal)).ToList();

    /// <summary>その種類と操作の、ただ1つの監査の記録の、前と後の中身。前の無い記録(作成)では、前は JSON の null。</summary>
    private async Task<(JsonElement Before, JsonElement After)> AuditJsonAsync(string targetType, string action)
    {
        var before = Assert.Single(await _app.QueryStringsAsync(
            $"SELECT coalesce(before::text, 'null') FROM audit_logs WHERE target_type = '{targetType}' AND action = '{action}'"));
        var after = Assert.Single(await _app.QueryStringsAsync(
            $"SELECT after::text FROM audit_logs WHERE target_type = '{targetType}' AND action = '{action}'"));
        return (JsonDocument.Parse(before).RootElement, JsonDocument.Parse(after).RootElement);
    }

    /// <summary>在庫を「商品:在庫:引当」で、商品のコードの順に並べる(見本の注文書の商品と、2行目の候補の商品)。</summary>
    private Task<List<string>> LevelsAsync() => _app.QueryStringsAsync(
        """
        SELECT p.code || ':' || sum(s.quantity) || ':' || sum(s.allocated_quantity)
        FROM stock_levels s JOIN products p ON p.id = s.product_id
        WHERE p.code IN ('P0001', 'P0002', 'P0011', 'P0023')
        GROUP BY p.code
        ORDER BY p.code
        """);

    private async Task<int> CountAsync(string from) =>
        int.Parse(Assert.Single(await _app.QueryStringsAsync($"SELECT count(*)::text FROM {from}")), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>確定で変わりうる表の、いまの行(表の名前・行の版(xmin)・行の中身)。操作の前とあとで比べて、何も変わっていないことを確かめる。</summary>
    private async Task<List<string>> RowsAsync()
    {
        var rows = new List<string>();
        foreach (var table in Tables)
        {
            rows.AddRange(await _app.QueryStringsAsync(
                $"SELECT '{table} ' || t.xmin::text || ' ' || t::text FROM {table} t ORDER BY t::text"));
        }

        return rows;
    }

    private List<string> StoredFiles() =>
        Directory.Exists(_app.FileStoreRoot)
            ? Directory.EnumerateFiles(_app.FileStoreRoot, "*", SearchOption.AllDirectories).ToList()
            : [];

    /// <summary>テストのしかけ:読み取り役を包み、読んだ回数を数える(決まりに反するファイルを、読み取り役に渡していないことを確かめる)。</summary>
    private sealed class CountingReader(IOrderDocumentReader inner) : IOrderDocumentReader
    {
        private int _count;

        public int Count => _count;

        public string Name => inner.Name;

        public Task<OrderDocumentReading> ReadAsync(OrderDocumentFile file, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _count);
            return inner.ReadAsync(file, cancellationToken);
        }
    }

    /// <summary>
    /// テストのしかけ:書類のファイルの置き場所を包み、頼んだときだけ、次にファイルを置くところで失敗させる(置き場所の思いがけない失敗)。
    /// 次にファイルを読むところの直前に、ほかの操作を1回だけ割り込ませることもできる
    /// (取り込みの確定が、取り込みを読んだあと・受注を作る前に、原本を読むところ)。
    /// 何も頼まなければ、包んだ置き場所のまま動く。
    /// </summary>
    private sealed class FaultyFileStore(IFileStore inner) : IFileStore
    {
        private int _failNextSave;
        private Func<Task>? _beforeNextRead;

        public void FailNextSave() => Interlocked.Exchange(ref _failNextSave, 1);

        /// <summary>次にファイルを読むところの直前に、1回だけ <paramref name="interruption"/> を動かす。</summary>
        public void BeforeNextRead(Func<Task> interruption) => _beforeNextRead = interruption;

        public Task SaveAsync(string sha256, ReadOnlyMemory<byte> content, CancellationToken cancellationToken = default) =>
            Interlocked.Exchange(ref _failNextSave, 0) == 1
                ? throw new IOException("置き場所に書けませんでした(テストのしかけ)。")
                : inner.SaveAsync(sha256, content, cancellationToken);

        public async Task<byte[]?> ReadAsync(string sha256, CancellationToken cancellationToken = default)
        {
            // 先に外してから動かす(割り込ませた操作の中で、もう一度割り込まないように)
            if (Interlocked.Exchange(ref _beforeNextRead, null) is { } interruption)
            {
                await interruption();
            }

            return await inner.ReadAsync(sha256, cancellationToken);
        }
    }
}
