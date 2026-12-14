using System.Globalization;
using System.Text.Json;
using TonyaKit.Application;
using TonyaKit.Application.Audit;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 監査の記録を探す(docs/phase-1.md 1-4 の画面「監査の記録(検索)」。期1-4の手順9)。
/// 期間(日本時間の日付の範囲。両端を含む)・対象の種類・操作・だれが(一部)・対象の番号(一部)で探せ、組み合わせられる。
/// 新しい順に、最大200件。それより多く合ったときは、新しい200件と、多かったことの印を返す。期間の向きが逆なら、探さずに断る。
/// 記録は、業務の操作を通さずに、記録の口に決めた中身で足す(時刻・名前・番号を、境目や特別な文字に合わせるため)。
/// どの記録も 2030年6月(日本時間)にして、テストの時計(2026年1月)で動く業務の操作の記録とは、期間が重ならないようにする。
/// テストごとに別のDBを使うが、ほかの記録(見本データや、業務の操作で残った記録)が混ざっても崩れないように、
/// 結果のうち、このテストで足した記録の並びを確かめ、結果の全部が、条件に合い、新しい順に並ぶことを確かめる。
/// </summary>
public sealed class AuditLogSearchTests : IAsyncLifetime
{
    private static readonly TimeSpan Japan = TimeSpan.FromHours(9);

    /// <summary>1マイクロ秒(DBの時刻の細かさ)。</summary>
    private static readonly TimeSpan Microsecond = TimeSpan.FromTicks(10);

    private readonly TestApp _app = new();

    private AuditLogService AuditLogs => _app.AuditLogs;

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Theory(DisplayName = "期間は、日本時間の日付の範囲で探す。両端の日を含み、始まりだけ・終わりだけでも探せる。日本時間の0時ちょうどは、その日に入る")]
    [InlineData("2030-06-10", "2030-06-10", "6/10 終わり,6/10 昼,6/10 始まり")]
    [InlineData("2030-06-10", null, "6/11 始まり,6/10 終わり,6/10 昼,6/10 始まり")]
    [InlineData(null, "2030-06-10", "6/10 終わり,6/10 昼,6/10 始まり,6/9 終わり")]
    [InlineData("2030-06-09", "2030-06-09", "6/9 終わり")]
    [InlineData("2030-06-11", "2030-06-11", "6/11 始まり")]
    [InlineData("2030-06-09", "2030-06-11", "6/11 始まり,6/10 終わり,6/10 昼,6/10 始まり,6/9 終わり")]
    [InlineData("2030-06-12", null, "")]
    [InlineData(null, "2030-06-08", "")]
    [InlineData(null, null, "6/11 始まり,6/10 終わり,6/10 昼,6/10 始まり,6/9 終わり")]
    [InlineData("0001-01-01", "9999-12-31", "6/11 始まり,6/10 終わり,6/10 昼,6/10 始まり,6/9 終わり")]
    [InlineData("0001-01-02", "9999-12-30", "6/11 始まり,6/10 終わり,6/10 昼,6/10 始まり,6/9 終わり")]
    public async Task Period_is_a_range_of_japan_dates(string? dateFrom, string? dateTo, string expected)
    {
        // 6/10 の始まり(日本時間の0時ちょうど。UTC では 6/9 の15時)と終わり(その1マイクロ秒前の次の日)の前後
        var tenth = new DateTimeOffset(2030, 6, 10, 0, 0, 0, Japan);
        var samples = await AddAsync(
            Sample("6/9 終わり", tenth - Microsecond),
            Sample("6/10 始まり", tenth),
            Sample("6/10 昼", tenth.AddHours(12)),
            Sample("6/10 終わり", tenth.AddDays(1) - Microsecond),
            Sample("6/11 始まり", tenth.AddDays(1)));

        await AssertFoundAsync(new AuditLogSearch(Date(dateFrom), Date(dateTo)), samples, expected);
    }

    [Theory(DisplayName = "対象の種類と操作で探せ、組み合わせられる")]
    [InlineData(AuditTargetType.SalesOrder, null, "受注の取消,受注の確定")]
    [InlineData(null, AuditAction.Cancel, "請求書の取消,受注の取消")]
    [InlineData(AuditTargetType.Invoice, AuditAction.Cancel, "請求書の取消")]
    [InlineData(AuditTargetType.StoredDocument, null, "書類の保存")]
    [InlineData(null, AuditAction.Issue, "請求書の発行")]
    [InlineData(AuditTargetType.Shipment, AuditAction.Cancel, "")]
    [InlineData(AuditTargetType.CustomerPayment, null, "")]
    [InlineData(null, null, "書類の保存,請求書の取消,請求書の発行,出荷の確定,受注の取消,受注の確定")]
    public async Task Target_type_and_action(AuditTargetType? targetType, AuditAction? action, string expected)
    {
        var start = new DateTimeOffset(2030, 6, 10, 9, 0, 0, Japan);
        var samples = await AddAsync(
            Sample("受注の確定", start, targetType: AuditTargetType.SalesOrder, action: AuditAction.Confirm),
            Sample("受注の取消", start.AddMinutes(1), targetType: AuditTargetType.SalesOrder, action: AuditAction.Cancel),
            Sample("出荷の確定", start.AddMinutes(2), targetType: AuditTargetType.Shipment, action: AuditAction.Confirm),
            Sample("請求書の発行", start.AddMinutes(3), targetType: AuditTargetType.Invoice, action: AuditAction.Issue),
            Sample("請求書の取消", start.AddMinutes(4), targetType: AuditTargetType.Invoice, action: AuditAction.Cancel),
            Sample("書類の保存", start.AddMinutes(5), targetType: AuditTargetType.StoredDocument, number: null, action: AuditAction.Store));

        await AssertFoundAsync(new AuditLogSearch(TargetType: targetType, Action: action), samples, expected);
    }

    [Theory(DisplayName = "だれがは、記録に残した名前の一部で探す(前後の空白は除く。空白だけなら、条件にしない)")]
    [InlineData("事務", "事務長,事務")]
    [InlineData(" 事務 ", "事務長,事務")]
    [InlineData("事務長", "事務長")]
    [InlineData("(見本)", "経理,管理者,倉庫,事務長,事務")]
    [InlineData("倉庫(見本)", "倉庫")]
    [InlineData("営業", "")]
    [InlineData("事務 (見本)", "")]
    [InlineData("   ", "経理,管理者,倉庫,事務長,事務")]
    public async Task Actor_name_matches_a_part(string actorName, string expected)
    {
        var start = new DateTimeOffset(2030, 6, 10, 9, 0, 0, Japan);
        var samples = await AddAsync(
            Sample("事務", start, actor: "事務(見本)"),
            Sample("事務長", start.AddMinutes(1), actor: "事務長(見本)"),
            Sample("倉庫", start.AddMinutes(2), actor: "倉庫(見本)"),
            Sample("管理者", start.AddMinutes(3), actor: "管理者(見本)"),
            Sample("経理", start.AddMinutes(4), actor: "経理(見本)"));

        await AssertFoundAsync(new AuditLogSearch(ActorName: actorName), samples, expected);
    }

    [Theory(DisplayName = "対象の番号は、番号の一部で探す(前後の空白は除く。英字の大文字と小文字は区別する)。番号の無い記録(会社の設定・保存した書類)は、番号で探すと当たらない")]
    [InlineData("SO-3006", "SO-0002,SO-0001")]
    [InlineData("0001", "IV-0001,SO-0001")]
    [InlineData(" IV-3006-0001 ", "IV-0001")]
    [InlineData("3006", "注文書,IV-0001,SO-0002,SO-0001")]
    [InlineData(".pdf", "注文書")]
    [InlineData(".PDF", "")]
    [InlineData("so-3006", "")]
    [InlineData("SO-3006-0003", "")]
    [InlineData(null, "設定,注文書,IV-0001,SO-0002,SO-0001")]
    public async Task Target_number_matches_a_part(string? targetNumber, string expected)
    {
        var start = new DateTimeOffset(2030, 6, 10, 9, 0, 0, Japan);
        var samples = await AddAsync(
            Sample("SO-0001", start, number: "SO-3006-0001"),
            Sample("SO-0002", start.AddMinutes(1), number: "SO-3006-0002"),
            Sample("IV-0001", start.AddMinutes(2), targetType: AuditTargetType.Invoice, number: "IV-3006-0001", action: AuditAction.Issue),
            Sample("注文書", start.AddMinutes(3), AuditTargetType.OrderDocumentIntake, "chumonsho-3006.pdf", AuditAction.Create),
            Sample("設定", start.AddMinutes(4), AuditTargetType.CompanySettings, null, AuditAction.Update));

        await AssertFoundAsync(new AuditLogSearch(TargetNumber: targetNumber), samples, expected);
    }

    public static TheoryData<string, string> SpecialCharacterSearches => new()
    {
        { "%", "\\%,%" },
        { "_", "_" },
        { "\\", "\\%,\\" },
        { "\\%", "\\%" },
        { "%の", "%" },
        { "_B", "_" },
        { "B", "ふつう,\\,_" },
    };

    [Theory(DisplayName = "だれがと対象の番号の % と _ と \\ は、ふつうの文字として探す(どこにでも当たる印や、印を外す印にしない)")]
    [MemberData(nameof(SpecialCharacterSearches))]
    public async Task Special_characters_are_plain_characters(string text, string expected)
    {
        // だれがと対象の番号に、同じ文字を入れておく
        var start = new DateTimeOffset(2030, 6, 10, 9, 0, 0, Japan);
        var samples = await AddAsync(
            Sample("%", start, actor: "100%の人", number: "100%の記録"),
            Sample("_", start.AddMinutes(1), actor: "A_B", number: "A_B"),
            Sample("\\", start.AddMinutes(2), actor: "A\\B", number: "A\\B"),
            Sample("\\%", start.AddMinutes(3), actor: "X\\%Y", number: "X\\%Y"),
            Sample("ふつう", start.AddMinutes(4), actor: "ABC", number: "ABC"));

        await AssertFoundAsync(new AuditLogSearch(ActorName: text), samples, expected);
        await AssertFoundAsync(new AuditLogSearch(TargetNumber: text), samples, expected);
    }

    [Theory(DisplayName = "5つの条件(期間・対象の種類・操作・だれが・対象の番号)を組み合わせて探せる(全部に合うものだけ)")]
    [InlineData("2030-06-10", "2030-06-11", AuditTargetType.Invoice, null, null, null, "請求の取消,請求の発行")]
    [InlineData("2030-06-10", "2030-06-11", null, AuditAction.Confirm, null, null, "受注Bの確定,出荷の確定")]
    [InlineData(null, null, AuditTargetType.SalesOrder, AuditAction.Confirm, "事務", null, "受注Bの確定,受注Aの確定")]
    [InlineData("2030-06-11", null, null, null, "管理者", null, "請求の取消,設定の変更")]
    [InlineData(null, null, null, null, "管理者", "3006", "請求の取消")]
    [InlineData("2030-06-09", "2030-06-10", null, null, "事務", "SO", "受注Aの確定")]
    [InlineData(null, "2030-06-10", null, null, null, "IV-3006-0001", "請求の発行")]
    [InlineData("2030-06-11", "2030-06-11", AuditTargetType.Invoice, AuditAction.Issue, null, null, "")]
    [InlineData("2030-06-12", "2030-06-12", AuditTargetType.StoredDocument, AuditAction.Store, "事務(見本)", null, "書類の保存")]
    [InlineData("2030-06-11", "2030-06-11", AuditTargetType.Invoice, AuditAction.Cancel, "管理者", "IV-3006", "請求の取消")]
    [InlineData("2030-06-11", "2030-06-11", AuditTargetType.Invoice, AuditAction.Cancel, "事務", "IV-3006", "")]
    public async Task Conditions_can_be_combined(
        string? dateFrom,
        string? dateTo,
        AuditTargetType? targetType,
        AuditAction? action,
        string? actorName,
        string? targetNumber,
        string expected)
    {
        var samples = await AddAsync(
            Sample("受注Aの確定", At(9, 10), AuditTargetType.SalesOrder, "SO-3006-0001", AuditAction.Confirm, "事務(見本)"),
            Sample("出荷の確定", At(10, 9), AuditTargetType.Shipment, "SH-3006-0001", AuditAction.Confirm, "倉庫(見本)"),
            Sample("請求の発行", At(10, 17), AuditTargetType.Invoice, "IV-3006-0001", AuditAction.Issue, "事務(見本)"),
            Sample("設定の変更", At(11, 8), AuditTargetType.CompanySettings, null, AuditAction.Update, "管理者(見本)"),
            Sample("請求の取消", At(11, 10), AuditTargetType.Invoice, "IV-3006-0001", AuditAction.Cancel, "管理者(見本)"),
            Sample("受注Bの確定", At(11, 11), AuditTargetType.SalesOrder, "SO-3006-0002", AuditAction.Confirm, "事務長(見本)"),
            Sample("書類の保存", At(12, 9), AuditTargetType.StoredDocument, null, AuditAction.Store, "事務(見本)"));

        await AssertFoundAsync(
            new AuditLogSearch(Date(dateFrom), Date(dateTo), targetType, action, actorName, targetNumber), samples, expected);

        // 2030年6月の、その日のその時刻(日本時間)
        static DateTimeOffset At(int day, int hour) => new(2030, 6, day, hour, 0, 0, Japan);
    }

    [Fact(DisplayName = "新しい順(時刻の新しい順)に並ぶ。同じ時刻の記録は、Id の大きい順(足した順によらない)")]
    public async Task Entries_are_newest_first_and_ties_are_ordered_by_id()
    {
        // 同じ時刻の3件は、Id の大きさの順と、足す順を、わざと変えておく
        var noon = new DateTimeOffset(2030, 6, 10, 12, 0, 0, Japan);
        var prefix = Guid.CreateVersion7(noon).ToString()[..24];
        Guid TieId(int last) => Guid.Parse(prefix + last.ToString("D12", CultureInfo.InvariantCulture));
        var samples = await AddAsync(
            Sample("同じ時刻 Id 2", noon) with { Id = TieId(2) },
            Sample("後", noon + Microsecond),
            Sample("同じ時刻 Id 3", noon) with { Id = TieId(3) },
            Sample("前", noon - Microsecond),
            Sample("同じ時刻 Id 1", noon) with { Id = TieId(1) });

        await AssertFoundAsync(new AuditLogSearch(), samples, "後,同じ時刻 Id 3,同じ時刻 Id 2,同じ時刻 Id 1,前");
    }

    [Theory(DisplayName = "条件に合う記録は、新しい順に、200件まで返す。201件目があれば、新しい200件と、200件より多かった印を返す(合わない記録は数えない)")]
    [InlineData(199)]
    [InlineData(200)]
    [InlineData(201)]
    [InlineData(250)]
    public async Task At_most_200_entries_are_returned(int count)
    {
        // 当たる記録(番号の頭が LIMIT-)を1秒ずつ足し、そのあとの時刻に、当たらない記録(番号の頭が OTHER-)を50件足す
        var start = new DateTimeOffset(2030, 6, 10, 0, 0, 0, Japan);
        var matching = Enumerable.Range(1, count)
            .Select(i => Sample($"LIMIT-{i:D4}", start.AddSeconds(i), number: $"LIMIT-{i:D4}"))
            .ToArray();
        var others = Enumerable.Range(1, 50)
            .Select(i => Sample($"OTHER-{i:D4}", start.AddHours(1).AddSeconds(i), number: $"OTHER-{i:D4}"))
            .ToArray();
        var samples = await AddAsync([.. matching, .. others]);

        var found = await AssertSearchedAsync(new AuditLogSearch(TargetNumber: "LIMIT-"));

        // 新しいほうから200件(201件目より古いものは返さない)
        var expected = matching.Reverse().Take(AuditLogSearchResult.MaxEntries).Select(sample => sample.Name);
        Assert.Equal(expected, Mine(found, samples));
        Assert.Equal(Math.Min(count, 200), found.Entries.Count);
        Assert.Equal(count > 200, found.HasMore);
    }

    [Fact(DisplayName = "条件を入れないときも、200件まで。201件あれば、いちばん古い1件を外して、200件より多かった印を返す")]
    public async Task At_most_200_entries_are_returned_without_conditions()
    {
        var start = new DateTimeOffset(2030, 6, 10, 0, 0, 0, Japan);
        var matching = Enumerable.Range(1, 201)
            .Select(i => Sample($"記録 {i:D3}", start.AddSeconds(i)))
            .ToArray();
        var samples = await AddAsync(matching);

        var found = await AssertSearchedAsync(new AuditLogSearch());

        Assert.Equal(matching.Skip(1).Reverse().Select(sample => sample.Name), Mine(found, samples));
        Assert.Equal(200, found.Entries.Count);
        Assert.True(found.HasMore);
    }

    [Theory(DisplayName = "期間の始まりが終わりより後なら、探さずに(DBに文を打たずに)、入力のまちがいを返す。ほかの条件があっても同じ")]
    [InlineData("2030-06-11", "2030-06-10", false)]
    [InlineData("2030-07-01", "2030-06-30", false)]
    [InlineData("2030-06-11", "2030-06-10", true)]
    public async Task Reversed_period_is_refused_without_searching(string dateFrom, string dateTo, bool withOtherConditions)
    {
        await AddAsync(Sample("6/10", new DateTimeOffset(2030, 6, 10, 12, 0, 0, Japan)));
        var search = withOtherConditions
            ? new AuditLogSearch(Date(dateFrom), Date(dateTo), AuditTargetType.SalesOrder, AuditAction.Confirm, "事務", "SO-")
            : new AuditLogSearch(Date(dateFrom), Date(dateTo));

        var (refused, statements) = await _app.Sql.RecordAsync(() => AuditLogs.SearchAsync(search));

        Assert.Equal(ApplicationErrors.AuditLogSearchDateRangeReversed, refused.Error);
        Assert.Equal("期間は、始まりの日を、終わりの日より後にはできません。", refused.Error!.Message);
        Assert.Empty(statements);
    }

    [Fact(DisplayName = "探すときは、どの条件でも、1つの文で読む(1つの文なので、同じ時点の中身になり、トランザクションは要らない)")]
    public async Task Search_is_one_statement()
    {
        var samples = await AddAsync(
            Sample("6/10", new DateTimeOffset(2030, 6, 10, 12, 0, 0, Japan), number: "SO-3006-0001", actor: "事務(見本)"));

        var (all, allStatements) = await _app.Sql.RecordAsync(() => AuditLogs.SearchAsync(new AuditLogSearch()));
        var (narrowed, narrowedStatements) = await _app.Sql.RecordAsync(() => AuditLogs.SearchAsync(new AuditLogSearch(
            new DateOnly(2030, 6, 10), new DateOnly(2030, 6, 10), AuditTargetType.SalesOrder, AuditAction.Confirm, "事務", "SO-")));

        Assert.Single(allStatements);
        Assert.Single(narrowedStatements);
        Assert.Equal(["6/10"], Mine(all.Value, samples));
        Assert.Equal(["6/10"], Mine(narrowed.Value, samples));
    }

    [Fact(DisplayName = "業務の操作(受注の確定)で残った記録も探せ、時刻・だれが・対象の種類と番号・操作・前と後(JSON)が、記録したとおりに返る")]
    public async Task Entry_from_a_business_operation_has_every_field()
    {
        var orderId = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        var confirmed = await _app.ConfirmAsync(orderId);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        var orderNumber = (await _app.SalesOrders.FindAsync(orderId))!.Number;

        // 確定した日(テストの時計の今日。日本時間)・種類・操作・だれがの一部・受注の番号をそろえて探す(受注の確定は1回だけなので、1件)
        var today = JapanCalendar.DateOf(TestApp.StartTime);
        var found = await AssertSearchedAsync(new AuditLogSearch(
            today, today, AuditTargetType.SalesOrder, AuditAction.Confirm, "事務", orderNumber));

        var entry = Assert.Single(found.Entries);
        Assert.False(found.HasMore);
        Assert.Equal(TestApp.StartTime, entry.OccurredAt);
        Assert.Equal(TestApp.OfficeClerk.Name, entry.ActorName);
        Assert.Equal(AuditTargetType.SalesOrder, entry.TargetType);
        Assert.Equal(orderNumber, entry.TargetNumber);
        Assert.Equal(AuditAction.Confirm, entry.Action);
        Assert.Equal("Draft", Json(entry.Before).GetProperty("Status").GetString());
        Assert.Equal("Confirmed", Json(entry.After).GetProperty("Status").GetString());
        Assert.Equal(24, Json(entry.After).GetProperty("Lines")[0].GetProperty("Quantity").GetInt32());
    }

    /// <summary>
    /// 探して、探せたこと(入力のまちがいでないこと)を確かめる。結果の全部が、条件に合い、新しい順(同じ時刻なら Id の大きい順)に並ぶことも確かめる
    /// (このテストで足していない記録が混ざっても、条件に合わないものは出ない)。
    /// </summary>
    private async Task<AuditLogSearchResult> AssertSearchedAsync(AuditLogSearch search)
    {
        var found = await AuditLogs.SearchAsync(search);
        Assert.True(found.IsSuccess, found.Error?.Message);
        Assert.All(found.Value.Entries, entry => Assert.True(Matches(entry, search), $"条件に合わない記録が出ました:{entry}"));
        Assert.Equal(
            found.Value.Entries.OrderByDescending(entry => entry.OccurredAt).ThenByDescending(entry => entry.Id).Select(entry => entry.Id),
            found.Value.Entries.Select(entry => entry.Id));
        return found.Value;
    }

    /// <summary>探して、このテストで足した記録のうち、当たったものが、期待の並び(呼び名をカンマで区切ったもの。新しい順)と同じことを確かめる。</summary>
    private async Task AssertFoundAsync(AuditLogSearch search, IReadOnlyDictionary<Guid, string> samples, string expected)
    {
        var found = await AssertSearchedAsync(search);
        Assert.Equal(expected.Split(',', StringSplitOptions.RemoveEmptyEntries), Mine(found, samples));
        Assert.False(found.HasMore);
    }

    /// <summary>結果のうち、このテストで足した記録の呼び名(結果の並びのまま)。</summary>
    private static List<string> Mine(AuditLogSearchResult found, IReadOnlyDictionary<Guid, string> samples) =>
        found.Entries.Where(entry => samples.ContainsKey(entry.Id)).Select(entry => samples[entry.Id]).ToList();

    /// <summary>
    /// 記録が条件に合うか(テストの側の、探し方の決まり)。期間は、記録の時刻の日本時間の日付で比べる。
    /// だれがと番号は、前後の空白を除いた文字を、そのまま含むか(% や _ や \ も、ふつうの文字)。
    /// </summary>
    private static bool Matches(AuditLogEntry entry, AuditLogSearch search)
    {
        var date = JapanCalendar.DateOf(entry.OccurredAt);
        return (search.DateFrom is not { } dateFrom || date >= dateFrom)
            && (search.DateTo is not { } dateTo || date <= dateTo)
            && (search.TargetType is not { } targetType || entry.TargetType == targetType)
            && (search.Action is not { } action || entry.Action == action)
            && (string.IsNullOrWhiteSpace(search.ActorName)
                || entry.ActorName.Contains(search.ActorName.Trim(), StringComparison.Ordinal))
            && (string.IsNullOrWhiteSpace(search.TargetNumber)
                || (entry.TargetNumber?.Contains(search.TargetNumber.Trim(), StringComparison.Ordinal) ?? false));
    }

    /// <summary>
    /// 記録を、業務の操作を通さずに、記録の口(作業のまとまり)から、決めた中身で足す。足した記録の Id から、呼び名を引ける形で返す。
    /// 後の中身には、呼び名を入れておく。
    /// </summary>
    private async Task<Dictionary<Guid, string>> AddAsync(params SampleLog[] samples)
    {
        var names = new Dictionary<Guid, string>();
        await using var unitOfWork = _app.Get<IUnitOfWorkFactory>().Begin();
        foreach (var sample in samples)
        {
            var log = AuditLog.Create(
                sample.Id ?? Guid.CreateVersion7(sample.OccurredAt),
                sample.OccurredAt,
                Guid.CreateVersion7(),
                sample.ActorName,
                sample.TargetType,
                Guid.CreateVersion7(),
                sample.TargetNumber,
                sample.Action,
                null,
                AuditTrail.ToJson(new { sample.Name })!);
            unitOfWork.AuditLogs.Add(log);
            names.Add(log.Id, sample.Name);
        }

        var saved = await unitOfWork.SaveChangesAsync();
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return names;
    }

    /// <summary>足す記録(既定は、事務の受注の確定)。</summary>
    private static SampleLog Sample(
        string name,
        DateTimeOffset occurredAt,
        AuditTargetType targetType = AuditTargetType.SalesOrder,
        string? number = "SO-3006-0001",
        AuditAction action = AuditAction.Confirm,
        string actor = "事務(見本)") =>
        new(name, occurredAt, actor, targetType, number, action);

    private static DateOnly? Date(string? text) =>
        text is null ? null : DateOnly.Parse(text, CultureInfo.InvariantCulture);

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement;
    }

    /// <summary>このテストで足す記録の中身(Name は、確かめるときの呼び名)。Id を渡さなければ、時刻から作る(時刻順のUUID)。</summary>
    private sealed record SampleLog(
        string Name,
        DateTimeOffset OccurredAt,
        string ActorName,
        AuditTargetType TargetType,
        string? TargetNumber,
        AuditAction Action,
        Guid? Id = null);
}
