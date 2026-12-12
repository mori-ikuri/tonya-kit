using System.Globalization;
using System.Text.Json;
using Microsoft.Playwright;
using TonyaKit.Application.Audit;
using TonyaKit.Domain.Audit;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Scenario.Tests;

/// <summary>
/// 監査の記録の画面(期1-4の手順9)。事務のアプリのリンクから開き、操作で残った記録を、期間(日本時間の日付)・対象の種類・操作・
/// だれが・対象の番号でしぼって探せること。200件より多く当たると、新しい200件と、条件をしぼるよう知らせが出ること。
/// 操作は、注文書の取り込み(見本の読み取り役が読めない画像を取り込む。取り込みの「作成」が、ファイル名を対象の番号にして残る)。
/// 取り込むだけで確定しないので、受注・在庫・保存した書類は変わらない。日付は、ほかの筋書きが使っていない 2027年7月。
/// 200件より多い記録は、記録の口から直接足す(番号の頭は AUDIT-SCREEN-、日付は、ほかの筋書きの記録が無い 2026年7月7日)。
/// 監査の記録は消せないので、足した記録は残る(ほかの筋書きは、監査の記録を番号で読むので、ぶつからない)。
/// </summary>
[Collection(ScenarioCollection.Name)]
public sealed class AuditLogScreenTests(ScenarioFixture fixture)
{
    private const string FirstFile = "audit-log-screen-0705.png";
    private const string SecondFile = "audit-log-screen-0706.png";
    private const string PreparedNumberPrefix = "AUDIT-SCREEN-";

    private static readonly TimeSpan Japan = TimeSpan.FromHours(9);

    /// <summary>1×1 の白い PNG の画像(注文書の取り込みの画面の筋書きと同じもの。見本の読み取り役の答えには無い)。</summary>
    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 0x00, 0x00, 0x00, 0x01,
        0x00, 0x00, 0x00, 0x01, 0x08, 0x02, 0x00, 0x00, 0x00, 0x90, 0x77, 0x53, 0xDE, 0x00, 0x00, 0x00, 0x0C, 0x49, 0x44, 0x41,
        0x54, 0x78, 0xDA, 0x63, 0xF8, 0xFF, 0xFF, 0x3F, 0x00, 0x05, 0xFE, 0x02, 0xFE, 0x33, 0x12, 0x95, 0x14, 0x00, 0x00, 0x00,
        0x00, 0x49, 0x45, 0x4E, 0x44, 0xAE, 0x42, 0x60, 0x82,
    ];

    [Fact(DisplayName = "監査の記録の画面で、注文書の取り込みで残った記録を、期間(日本時間の日付)・対象の種類・操作・だれが・対象の番号でしぼって探せる。種類と操作は日本語の名前で出て、前と後の中身(JSON)を開いて見られる。期間の向きが逆なら断る。200件より多く当たると、新しい200件と、条件をしぼるよう知らせが出る")]
    public Task Audit_logs_can_be_narrowed_down_on_the_screen() => fixture.RunAsync("audit-log-screen", async page =>
    {
        // 200件より多い記録(2026/07/07 12:00 から1秒ずつ、201件)を、先に置いておく
        await fixture.AddAuditLogsAsync(PreparedLogs(201));

        // 7/5(月)9:00、事務が、見本の読み取り役が読めない画像を取り込む
        fixture.Clock.Set(new DateTimeOffset(2027, 7, 5, 9, 0, 0, Japan));
        await page.SignInAsync(fixture.OfficeUrl, SampleAccounts.Office);
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = FirstFile, MimeType = "image/png", Buffer = Png });

        // 7/6(火)0:00、もう1つ取り込む(日本時間の0時ちょうどすぎ。UTC では、まだ 7/5 の15時)
        fixture.Clock.Set(new DateTimeOffset(2027, 7, 6, 0, 0, 0, Japan));
        await page.OpenOrderIntakeAsync(fixture.OfficeUrl);
        await page.ReadOrderDocumentAsync(new FilePayload { Name = SecondFile, MimeType = "image/png", Buffer = Png });

        // 事務のアプリのリンクから、監査の記録の画面を開く。はじめは、条件なしで探す(記録は200件より多いので、知らせが出る)
        await page.GotoAsync(fixture.OfficeUrl + "/sales-orders");
        await page.Heading("受注の一覧").WaitForAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "監査の記録", Exact = true }).ClickAsync();
        await page.Heading("監査の記録").WaitForAsync();
        await page.GetByTestId("search-results").And(page.Locator("[data-search='1']"))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        await AssertTooManyAsync(page);

        // 対象の種類と操作の選び肢は、どれも日本語の名前(識別子のまま出ているものが無い)
        await AssertJapaneseOptionsAsync(page.GetByLabel("対象の種類", new() { Exact = true }), "(どの種類も)", Enum.GetValues<AuditTargetType>().Length);
        await AssertJapaneseOptionsAsync(page.GetByLabel("操作", new() { Exact = true }), "(どの操作も)", Enum.GetValues<AuditAction>().Length);

        // 対象の番号(一部)で探す:2つの取り込みの「作成」が、新しい順に出る。時刻は日本時間、種類と操作は日本語の名前
        var rows = await SearchAsync(page, new(Number: "audit-log-screen-070"));
        Assert.Equal(
            [(SecondFile, "事務(見本)", "注文書の取り込み", "作成"), (FirstFile, "事務(見本)", "注文書の取り込み", "作成")],
            rows.Select(row => (row.Number, row.Actor, row.TargetType, row.Action)));
        Assert.Matches(@"^2027/07/06 00:0\d:\d\d$", rows[0].OccurredAt);
        Assert.Matches(@"^2027/07/05 09:0\d:\d\d$", rows[1].OccurredAt);
        Assert.Equal("2 件", await page.GetByTestId("log-count").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("too-many").CountAsync());

        // 期間は、日本時間の日付で、両端の日を含む。7/6 0時ちょうどすぎの記録は、7/6 に入る(7/5 には入らない)
        rows = await SearchAsync(page, new(DateFrom: "2027-07-06", DateTo: "2027-07-06", Number: "audit-log-screen-070"));
        Assert.Equal([SecondFile], rows.Select(row => row.Number));
        rows = await SearchAsync(page, new(DateFrom: "2027-07-05", DateTo: "2027-07-05", Number: "audit-log-screen-070"));
        Assert.Equal([FirstFile], rows.Select(row => row.Number));
        rows = await SearchAsync(page, new(DateFrom: "2027-07-05", Number: "audit-log-screen-070"));
        Assert.Equal([SecondFile, FirstFile], rows.Select(row => row.Number));

        // 5つの条件をそろえて、1件にしぼる。前と後の中身(JSON)は、開くと見える(作成なので、前は無い)
        rows = await SearchAsync(page, new("2027-07-05", "2027-07-05", "注文書の取り込み", "作成", "事務", "0705"));
        Assert.Equal([FirstFile], rows.Select(row => row.Number));
        var row = page.GetByTestId("log-row");
        var after = row.GetByTestId("log-after");
        Assert.False(await after.IsVisibleAsync());
        await row.GetByText("前と後を見る").ClickAsync();
        await after.WaitForAsync();
        Assert.Equal("(なし)", await row.GetByTestId("log-before").InnerTextAsync());
        using (var json = JsonDocument.Parse(await after.InnerTextAsync()))
        {
            Assert.Equal(FirstFile, json.RootElement.GetProperty("FileName").GetString());
            Assert.Equal("Read", json.RootElement.GetProperty("Status").GetString());
            Assert.Equal(Png.Length, json.RootElement.GetProperty("Size").GetInt32());
        }

        // 条件が1つでも合わなければ、当たらない(種類・操作・だれが)
        foreach (var conditions in new Conditions[]
        {
            new("2027-07-05", "2027-07-05", "受注", "作成", "事務", "0705"),
            new("2027-07-05", "2027-07-05", "注文書の取り込み", "確定", "事務", "0705"),
            new("2027-07-05", "2027-07-05", "注文書の取り込み", "作成", "倉庫", "0705"),
        })
        {
            Assert.Empty(await SearchAsync(page, conditions));
            await page.GetByTestId("no-logs").WaitForAsync();
        }

        // 期間の向きが逆なら、探さずに断る(入れた条件は残る)
        rows = await SearchAsync(page, new(DateFrom: "2027-07-06", DateTo: "2027-07-05", Number: "audit-log-screen-070"));
        Assert.Empty(rows);
        Assert.Equal("期間は、始まりの日を、終わりの日より後にはできません。", await page.GetByTestId("error").InnerTextAsync());
        Assert.Equal(0, await page.GetByTestId("no-logs").CountAsync());
        Assert.Equal("2027-07-06", await page.GetByLabel("期間(この日から)").InputValueAsync());

        // 置いておいた201件の日で探すと、新しい200件(いちばん古い1件を除く)と、条件をしぼるよう知らせが出る
        rows = await SearchAsync(page, new(DateFrom: "2026-07-07", DateTo: "2026-07-07"));
        Assert.Equal(0, await page.GetByTestId("error").CountAsync());
        await AssertTooManyAsync(page);
        Assert.Equal(
            Enumerable.Range(2, 200).Reverse().Select(PreparedNumber),
            rows.Select(row => row.Number));
        Assert.Equal("2026/07/07 12:03:21", rows[0].OccurredAt);

        // 番号でしぼると、知らせは消える
        rows = await SearchAsync(page, new(DateFrom: "2026-07-07", DateTo: "2026-07-07", Number: PreparedNumberPrefix + "020"));
        Assert.Equal([PreparedNumber(201), PreparedNumber(200)], rows.Select(row => row.Number));
        Assert.Equal(0, await page.GetByTestId("too-many").CountAsync());
    });

    /// <summary>
    /// 200件より多く当たったときの画面:条件をしぼるよう知らせが出て、新しい200件だけが出る。
    /// </summary>
    private static async Task AssertTooManyAsync(IPage page)
    {
        Assert.Equal(
            $"{AuditLogSearchResult.MaxEntries}件より多いので、条件をしぼってください。",
            (await page.GetByTestId("too-many").InnerTextAsync()).Trim());
        Assert.Equal($"{AuditLogSearchResult.MaxEntries} 件", await page.GetByTestId("log-count").InnerTextAsync());
        Assert.Equal(AuditLogSearchResult.MaxEntries, await page.GetByTestId("log-row").CountAsync());
    }

    /// <summary>選ぶ欄の選び肢が、「どれも」と、種類の数だけの日本語の名前(英字だけの識別子ではない。重ならない)であることを確かめる。</summary>
    private static async Task AssertJapaneseOptionsAsync(ILocator select, string any, int count)
    {
        var options = await select.Locator("option").AllInnerTextsAsync();
        Assert.Equal(any, options[0]);
        Assert.Equal(count, options.Count - 1);
        Assert.All(options.Skip(1), option => Assert.DoesNotMatch("^[A-Za-z]+$", option));
        Assert.Equal(options.Count, options.Distinct().Count());
    }

    /// <summary>
    /// 条件を入れ直して探し、出た行を返す(入れない条件は、空か「どれも」にする)。
    /// 探し終えるのを、結果の欄の印(探し終えた回数)が1つ進むことで待つ(前の結果を読まないように)。
    /// </summary>
    private static async Task<IReadOnlyList<LogRow>> SearchAsync(IPage page, Conditions conditions)
    {
        await page.GetByLabel("期間(この日から)").FillAsync(conditions.DateFrom ?? "");
        await page.GetByLabel("期間(この日まで)").FillAsync(conditions.DateTo ?? "");
        await page.GetByLabel("対象の種類", new() { Exact = true })
            .SelectOptionAsync(new SelectOptionValue { Label = conditions.TargetType ?? "(どの種類も)" });
        await page.GetByLabel("操作", new() { Exact = true })
            .SelectOptionAsync(new SelectOptionValue { Label = conditions.Action ?? "(どの操作も)" });
        await page.GetByLabel("だれが(名前の一部)").FillAsync(conditions.Actor ?? "");
        await page.GetByLabel("対象の番号(番号の一部)").FillAsync(conditions.Number ?? "");

        var results = page.GetByTestId("search-results");
        var searched = int.Parse(await results.GetAttributeAsync("data-search") ?? "0", CultureInfo.InvariantCulture);
        await page.GetByTestId("search").ClickAsync();

        // 入力のまちがいのときは、結果の欄が空(見えない)なので、欄があることだけを待つ
        await results.And(page.Locator($"[data-search='{searched + 1}']"))
            .WaitForAsync(new() { State = WaitForSelectorState.Attached });
        return await RowsAsync(page);
    }

    /// <summary>結果の表の行(画面に出たまま)。</summary>
    private static async Task<IReadOnlyList<LogRow>> RowsAsync(IPage page)
    {
        var rows = page.GetByTestId("log-row");
        var times = await rows.GetByTestId("log-occurred-at").AllInnerTextsAsync();
        var actors = await rows.GetByTestId("log-actor").AllInnerTextsAsync();
        var types = await rows.GetByTestId("log-target-type").AllInnerTextsAsync();
        var numbers = await rows.GetByTestId("log-target-number").AllInnerTextsAsync();
        var actions = await rows.GetByTestId("log-action").AllInnerTextsAsync();
        return times.Select((time, i) => new LogRow(time, actors[i], types[i], numbers[i], actions[i])).ToList();
    }

    /// <summary>
    /// 置いておく記録(2026/07/07 12:00 の i 秒あと。日本時間)。番号は AUDIT-SCREEN- と4桁の連番、だれがは筋書きの準備。
    /// </summary>
    private static List<AuditLog> PreparedLogs(int count) =>
        Enumerable.Range(1, count)
            .Select(i =>
            {
                var occurredAt = new DateTimeOffset(2026, 7, 7, 12, 0, 0, Japan).AddSeconds(i);
                return AuditLog.Create(
                    Guid.CreateVersion7(occurredAt),
                    occurredAt,
                    Guid.CreateVersion7(),
                    "筋書きの準備(見本)",
                    AuditTargetType.SalesOrder,
                    Guid.CreateVersion7(),
                    PreparedNumber(i),
                    AuditAction.Confirm,
                    null,
                    $$"""{"Index": {{i}}}""");
            })
            .ToList();

    private static string PreparedNumber(int index) =>
        PreparedNumberPrefix + index.ToString("D4", CultureInfo.InvariantCulture);

    /// <summary>探す条件(画面に入れる文字。対象の種類と操作は、選び肢の名前)。</summary>
    private sealed record Conditions(
        string? DateFrom = null,
        string? DateTo = null,
        string? TargetType = null,
        string? Action = null,
        string? Actor = null,
        string? Number = null);

    /// <summary>結果の表の1行(時刻・だれが・対象の種類・対象の番号・操作。画面に出たまま)。</summary>
    private sealed record LogRow(string OccurredAt, string Actor, string TargetType, string Number, string Action);
}
