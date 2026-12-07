using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Documents;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Documents;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 書類の保存(docs/phase-1.md 1-1 の手順6)。
/// 版とハッシュ値・差し替え・探す口(取引の年月日・金額・取引先)・消せないこと・監査の記録。
/// </summary>
public sealed class StoredDocumentTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    private StoredDocumentService Documents => _app.Documents;

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "保存すると版1ができ、ハッシュ値(SHA-256)・保存した人と時刻が残る。ファイルは、同じ中身で開ける")]
    public async Task Storing_creates_version_one_with_hash_and_who_and_when()
    {
        var content = Content("注文書 1枚目");

        var saved = await StoreAsync(Upload(content: content));

        Assert.Equal(1, saved.Version);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.NotNull(detail);
        Assert.Equal(StoredDocumentType.OrderDocument, detail.DocumentType);
        var version = Assert.Single(detail.Versions);
        Assert.Equal(1, version.Version);
        Assert.Equal(new DateOnly(2027, 1, 10), version.TransactionDate);
        Assert.Equal(10_000m, version.Amount);
        Assert.Equal("架空商店", version.CounterpartyName);
        Assert.Equal("chumonsho.pdf", version.FileName);
        Assert.Equal("application/pdf", version.ContentType);
        Assert.Equal(Sha256Hex(content), version.Sha256);
        Assert.Equal(content.Length, version.Size);
        Assert.Equal(TestApp.OfficeClerk.UserId, version.StoredByUserId);
        Assert.Equal(TestApp.OfficeClerk.Name, version.StoredByName);
        Assert.Equal(TestApp.StartTime, version.StoredAt);

        var opened = await Documents.OpenAsync(saved.Id, 1);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.Equal(content, opened.Value.Content);
        Assert.Equal("chumonsho.pdf", opened.Value.FileName);
        Assert.Equal("application/pdf", opened.Value.ContentType);
    }

    [Fact(DisplayName = "差し替えると版が増え、前の版も残る。版の履歴を、古い順に読める")]
    public async Task Replacing_adds_a_version_and_keeps_the_previous_one()
    {
        var first = Content("請求書 はじめのもの");
        var second = Content("請求書 直したもの");
        var saved = await StoreAsync(Upload(StoredDocumentType.SupplierInvoice, content: first));
        _app.Clock.Advance(TimeSpan.FromHours(1));

        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 12_000m, fileName: "seikyusho-2.pdf", content: second),
            TestApp.OfficeClerk);

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        Assert.Equal(new StoredDocumentSaved(saved.Id, 2), replaced.Value);

        var detail = await Documents.FindAsync(saved.Id);
        Assert.NotNull(detail);
        Assert.Equal(StoredDocumentType.SupplierInvoice, detail.DocumentType);
        Assert.Equal([1, 2], detail.Versions.Select(version => version.Version));

        // 前の版は、そのまま
        var previous = detail.Versions[0];
        Assert.Equal(10_000m, previous.Amount);
        Assert.Equal("chumonsho.pdf", previous.FileName);
        Assert.Equal(Sha256Hex(first), previous.Sha256);
        Assert.Equal(TestApp.StartTime, previous.StoredAt);

        Assert.Equal(12_000m, detail.Latest.Amount);
        Assert.Equal("seikyusho-2.pdf", detail.Latest.FileName);
        Assert.Equal(Sha256Hex(second), detail.Latest.Sha256);
        Assert.Equal(TestApp.StartTime.AddHours(1), detail.Latest.StoredAt);

        // どちらの版のファイルも開ける
        Assert.Equal(first, (await Documents.OpenAsync(saved.Id, 1)).Value.Content);
        Assert.Equal(second, (await Documents.OpenAsync(saved.Id, 2)).Value.Content);
    }

    [Fact(DisplayName = "見ていた版のあとに、ほかの人が差し替えていたら、「ぶつかった」になり、何も足さない")]
    public async Task Replacing_from_an_old_version_conflicts()
    {
        var saved = await StoreAsync(Upload());
        var replaced = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), TestApp.OfficeClerk);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        // 版1を見ていた画面から、差し替えを頼む
        var stale = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 99_999m), TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.Equal([1, 2], detail!.Versions.Select(version => version.Version));
        Assert.DoesNotContain(detail.Versions, version => version.Amount == 99_999m);

        // 監査の記録も、保存と1回目の差し替えの2つだけ
        Assert.Equal([AuditAction.Store, AuditAction.Replace], (await AuditLogsAsync()).Select(log => log.Action));
    }

    [Fact(DisplayName = "同じ時に2人が同じ版の次を足しても、版の番号は重ならない(あとの人は「ぶつかった」)")]
    public async Task Concurrent_replacements_do_not_share_a_version_number()
    {
        var saved = await StoreAsync(Upload());
        var factory = _app.Get<IUnitOfWorkFactory>();

        // 2人が、同じ時に版1を読み出し、それぞれ版2を足す
        await using var first = factory.Begin();
        await using var second = factory.Begin();
        var firstDocument = await first.StoredDocuments.FindAsync(saved.Id);
        var secondDocument = await second.StoredDocuments.FindAsync(saved.Id);
        Assert.NotNull(firstDocument);
        Assert.NotNull(secondDocument);
        Assert.True(firstDocument.Replace(Guid.CreateVersion7(), VersionInput("1人目の取引先")).IsSuccess);
        Assert.True(secondDocument.Replace(Guid.CreateVersion7(), VersionInput("2人目の取引先")).IsSuccess);

        Assert.True((await first.SaveChangesAsync()).IsSuccess);
        var late = await second.SaveChangesAsync();

        Assert.Equal(ApplicationErrors.Conflict, late.Error);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.Equal([1, 2], detail!.Versions.Select(version => version.Version));
        Assert.Equal("1人目の取引先", detail.Latest.CounterpartyName);
    }

    [Fact(DisplayName = "入力のまちがいでは、書類も、監査の記録も、ファイルも残さない")]
    public async Task Invalid_input_leaves_nothing()
    {
        var failed = await Documents.StoreAsync(Upload(counterparty: "  "), TestApp.OfficeClerk);

        Assert.Equal(DocumentErrors.CounterpartyRequired, failed.Error);
        Assert.Empty(await Documents.SearchAsync(new StoredDocumentSearch()));
        Assert.Empty(await AuditLogsAsync());
        Assert.Empty(StoredFiles());
    }

    [Fact(DisplayName = "差し替えの入力のまちがいでは、版は増えない")]
    public async Task Invalid_replacement_adds_no_version()
    {
        var saved = await StoreAsync(Upload());

        var failed = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, content: []), TestApp.OfficeClerk);

        Assert.Equal(DocumentErrors.EmptyContent, failed.Error);
        Assert.Single((await Documents.FindAsync(saved.Id))!.Versions);
        Assert.Single(await AuditLogsAsync());
    }

    [Fact(DisplayName = "無い書類・無い版は、差し替えられない・開けない")]
    public async Task Missing_document_cannot_be_replaced_or_opened()
    {
        var missing = Guid.CreateVersion7();

        Assert.Null(await Documents.FindAsync(missing));
        Assert.Equal(
            ApplicationErrors.StoredDocumentNotFound,
            (await Documents.ReplaceAsync(Replacement(missing, expectedVersion: 1), TestApp.OfficeClerk)).Error);
        Assert.Equal(ApplicationErrors.StoredDocumentNotFound, (await Documents.OpenAsync(missing, 1)).Error);

        var saved = await StoreAsync(Upload());
        Assert.Equal(ApplicationErrors.StoredDocumentNotFound, (await Documents.OpenAsync(saved.Id, 2)).Error);
    }

    [Fact(DisplayName = "同じ中身のファイルは、置き場所に1つだけ置く(どの書類からも開ける)")]
    public async Task Same_content_is_stored_once()
    {
        var content = Content("同じ中身");

        var first = await StoreAsync(Upload(content: content));
        var second = await StoreAsync(Upload(StoredDocumentType.DeliveryNote, content: content));

        Assert.Single(StoredFiles());
        Assert.Equal(content, (await Documents.OpenAsync(first.Id, 1)).Value.Content);
        Assert.Equal(content, (await Documents.OpenAsync(second.Id, 1)).Value.Content);
    }

    [Fact(DisplayName = "置き場所のファイルが書き換えられていたら、開くときに見つける(ハッシュ値が合わない)")]
    public async Task Changed_file_is_found_when_opening()
    {
        var content = Content("元の中身");
        var saved = await StoreAsync(Upload(content: content));
        var path = Assert.Single(StoredFiles());
        Assert.Equal(Sha256Hex(content), Path.GetFileName(path));

        await File.WriteAllBytesAsync(path, Content("書き換えた中身"));

        Assert.Equal(ApplicationErrors.StoredFileChanged, (await Documents.OpenAsync(saved.Id, 1)).Error);
    }

    [Fact(DisplayName = "置き場所のファイルが無くなっていたら、開くときに知らせる")]
    public async Task Missing_file_is_reported_when_opening()
    {
        var saved = await StoreAsync(Upload());

        File.Delete(Assert.Single(StoredFiles()));

        Assert.Equal(ApplicationErrors.StoredFileMissing, (await Documents.OpenAsync(saved.Id, 1)).Error);
    }

    [Theory(DisplayName = "取引の年月日(範囲)・金額(範囲)・取引先で探せ、2つ以上を組み合わせられる(範囲は両端を含む)")]
    [InlineData("2027-01-01", "2027-01-31", null, null, null, "A,B")]
    [InlineData("2027-02-05", null, null, null, null, "C,D")]
    [InlineData(null, "2027-01-20", null, null, null, "A,B")]
    [InlineData(null, null, 8_800, 10_000, null, "A,C")]
    [InlineData(null, null, 100_000, null, null, "D")]
    [InlineData(null, null, null, null, "架空商店", "A,C")]
    [InlineData(null, null, null, null, " 物産 ", "B")]
    [InlineData("2027-01-01", "2027-01-31", 50_000, null, null, "B")]
    [InlineData("2027-02-01", "2027-02-28", null, null, "架空", "C")]
    [InlineData(null, null, 10_000, 200_000, "食品", "D")]
    [InlineData("2027-01-01", "2027-02-28", 1, 9_000, "商店", "C")]
    [InlineData(null, null, null, null, null, "A,B,C,D")]
    [InlineData("2027-03-01", null, null, null, null, "")]
    [InlineData("2027-01-31", "2027-01-01", null, null, null, "")]
    public async Task Search_by_date_amount_and_counterparty(
        string? dateFrom, string? dateTo, int? amountFrom, int? amountTo, string? counterparty, string expected)
    {
        var samples = await StoreSearchSamplesAsync();

        var found = await Documents.SearchAsync(new StoredDocumentSearch(
            Date(dateFrom), Date(dateTo), amountFrom, amountTo, counterparty));

        // 取引の年月日の順に出る
        var names = expected.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(names.Select(name => samples[name]), found.Select(document => document.Id));
    }

    [Fact(DisplayName = "探すときは、それぞれの書類の、いちばん新しい版の項目と比べる")]
    public async Task Search_uses_the_latest_version()
    {
        var saved = await StoreAsync(Upload(amount: 10_000m));
        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 30_000m), TestApp.OfficeClerk);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        Assert.Empty(await Documents.SearchAsync(new StoredDocumentSearch(AmountFrom: 10_000m, AmountTo: 10_000m)));
        var found = Assert.Single(await Documents.SearchAsync(new StoredDocumentSearch(AmountFrom: 30_000m, AmountTo: 30_000m)));
        Assert.Equal(saved.Id, found.Id);
        Assert.Equal(2, found.Latest.Version);
        Assert.Equal(30_000m, found.Latest.Amount);

        // 版が2つあっても、1つの書類として1回だけ出る
        Assert.Single(await Documents.SearchAsync(new StoredDocumentSearch()));
    }

    [Fact(DisplayName = "取引先の % と _ は、ふつうの文字として探す")]
    public async Task Counterparty_wildcards_are_plain_characters()
    {
        var percent = await StoreAsync(Upload(counterparty: "100%商店"));
        await StoreAsync(Upload(counterparty: "架空商店"));

        var found = Assert.Single(await Documents.SearchAsync(new StoredDocumentSearch(Counterparty: "%")));
        Assert.Equal(percent.Id, found.Id);
        Assert.Empty(await Documents.SearchAsync(new StoredDocumentSearch(Counterparty: "_")));
    }

    [Fact(DisplayName = "保存と差し替えが、監査の記録に、だれが・いつ・前と後つきで残る")]
    public async Task Store_and_replace_are_recorded_in_the_audit_log()
    {
        var first = Content("はじめのもの");
        var second = Content("差し替えたもの");
        var saved = await StoreAsync(Upload(content: first));
        _app.Clock.Advance(TimeSpan.FromMinutes(10));
        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 11_000m, content: second), TestApp.OfficeClerk);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        var logs = await AuditLogsAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, log =>
        {
            Assert.Equal(AuditTargetType.StoredDocument, log.TargetType);
            Assert.Equal(saved.Id, log.TargetId);
            Assert.Null(log.TargetNumber);
            Assert.Equal(TestApp.OfficeClerk.UserId, log.ActorUserId);
            Assert.Equal(TestApp.OfficeClerk.Name, log.ActorName);
        });

        var store = logs[0];
        Assert.Equal(AuditAction.Store, store.Action);
        Assert.Equal(TestApp.StartTime, store.OccurredAt);
        Assert.Null(store.Before);
        var stored = Json(store.After);
        Assert.Equal("OrderDocument", stored.GetProperty("DocumentType").GetString());
        Assert.Equal(1, stored.GetProperty("Version").GetInt32());
        Assert.Equal(10_000m, stored.GetProperty("Amount").GetDecimal());
        Assert.Equal(Sha256Hex(first), stored.GetProperty("Sha256").GetString());

        var replace = logs[1];
        Assert.Equal(AuditAction.Replace, replace.Action);
        Assert.Equal(TestApp.StartTime.AddMinutes(10), replace.OccurredAt);
        var before = Json(replace.Before);
        var after = Json(replace.After);
        Assert.Equal(1, before.GetProperty("Version").GetInt32());
        Assert.Equal(10_000m, before.GetProperty("Amount").GetDecimal());
        Assert.Equal(Sha256Hex(first), before.GetProperty("Sha256").GetString());
        Assert.Equal(2, after.GetProperty("Version").GetInt32());
        Assert.Equal(11_000m, after.GetProperty("Amount").GetDecimal());
        Assert.Equal(Sha256Hex(second), after.GetProperty("Sha256").GetString());
    }

    [Theory(DisplayName = "DBに直接つないでも、保存した書類と版は、書き換えられない・消せない")]
    [InlineData("UPDATE stored_documents SET document_type = 'Invoice'")]
    [InlineData("DELETE FROM stored_documents")]
    [InlineData("TRUNCATE stored_documents CASCADE")]
    [InlineData("UPDATE stored_document_versions SET amount = 1")]
    [InlineData("UPDATE stored_document_versions SET sha256 = repeat('0', 64)")]
    [InlineData("UPDATE stored_document_versions SET version = 9")]
    [InlineData("DELETE FROM stored_document_versions")]
    [InlineData("TRUNCATE stored_document_versions")]
    public async Task Documents_cannot_be_changed_or_deleted_in_the_database(string sql)
    {
        var saved = await StoreAsync(Upload());
        var before = await Documents.FindAsync(saved.Id);

        var exception = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(sql));

        Assert.Contains("足すだけの表", exception.MessageText);
        var after = await Documents.FindAsync(saved.Id);
        Assert.NotNull(after);
        Assert.Equal(before!.DocumentType, after.DocumentType);
        Assert.Equal(before.Versions, after.Versions);
    }

    [Theory(DisplayName = "作業のまとまりの中で、書類や版を書き換え・消そうとしても、保存の前に止まる(トリガーの手前の守り)")]
    [InlineData("書類の種類を書き換える")]
    [InlineData("版の金額を書き換える")]
    [InlineData("版を消す")]
    public async Task Unit_of_work_refuses_to_change_documents(string change)
    {
        var saved = await StoreAsync(Upload());

        // 書類の口(IStoredDocumentRepository)には、足す操作しか無い。ここでは、中の DbContext をじかに使って、まちがいを作る
        var db = _app.CreateDbContext();
        await using var unitOfWork = new EfUnitOfWork(db);
        var document = await db.StoredDocuments.SingleAsync();
        var version = Assert.Single(document.Versions);
        switch (change)
        {
            case "書類の種類を書き換える":
                db.Entry(document).Property(entry => entry.DocumentType).CurrentValue = StoredDocumentType.Invoice;
                break;
            case "版の金額を書き換える":
                db.Entry(version).Property(entry => entry.Amount).CurrentValue = 1m;
                break;
            default:
                db.StoredDocumentVersions.Remove(version);
                break;
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.SaveChangesAsync());

        Assert.Contains("足すだけ", exception.Message);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.Equal(StoredDocumentType.OrderDocument, detail!.DocumentType);
        Assert.Equal(10_000m, Assert.Single(detail.Versions).Amount);
    }

    /// <summary>
    /// 探す口の見本(4つの書類)。名前は、テストの期待の書き方(A〜D)。
    /// A:2027-01-10・10,000円・架空商店/B:2027-01-20・55,000円・みなも物産/
    /// C:2027-02-05・8,800円・架空商店 本店/D:2027-02-15・120,000円・そらいろ食品。
    /// </summary>
    private async Task<Dictionary<string, Guid>> StoreSearchSamplesAsync()
    {
        // 保存の順と、取引の年月日の順を、わざと変えておく
        var d = await StoreAsync(Upload(transactionDate: new(2027, 2, 15), amount: 120_000m, counterparty: "そらいろ食品"));
        var b = await StoreAsync(Upload(transactionDate: new(2027, 1, 20), amount: 55_000m, counterparty: "みなも物産"));
        var c = await StoreAsync(Upload(transactionDate: new(2027, 2, 5), amount: 8_800m, counterparty: "架空商店 本店"));
        var a = await StoreAsync(Upload(transactionDate: new(2027, 1, 10), amount: 10_000m, counterparty: "架空商店"));

        return new Dictionary<string, Guid> { ["A"] = a.Id, ["B"] = b.Id, ["C"] = c.Id, ["D"] = d.Id };
    }

    private async Task<StoredDocumentSaved> StoreAsync(StoredDocumentUpload upload)
    {
        var saved = await Documents.StoreAsync(upload, TestApp.OfficeClerk);
        Assert.True(saved.IsSuccess, saved.Error?.Message);
        return saved.Value;
    }

    private static StoredDocumentUpload Upload(
        StoredDocumentType documentType = StoredDocumentType.OrderDocument,
        DateOnly? transactionDate = null,
        decimal amount = 10_000m,
        string counterparty = "架空商店",
        byte[]? content = null) => new(
        documentType,
        transactionDate ?? new DateOnly(2027, 1, 10),
        amount,
        counterparty,
        "chumonsho.pdf",
        "application/pdf",
        content ?? Content($"見本の書類 {Guid.NewGuid()}"));

    private static StoredDocumentReplacement Replacement(
        Guid documentId,
        int expectedVersion,
        decimal amount = 10_000m,
        string fileName = "chumonsho-2.pdf",
        byte[]? content = null) => new(
        documentId,
        expectedVersion,
        new DateOnly(2027, 1, 10),
        amount,
        "架空商店",
        fileName,
        "application/pdf",
        content ?? Content($"差し替えた書類 {Guid.NewGuid()}"));

    /// <summary>ファイルの置き場所を通さずに、版の中身だけを作る(DBの守りを確かめるときに使う)。</summary>
    private static StoredDocumentVersionInput VersionInput(string counterparty)
    {
        var content = Content(counterparty);
        return new StoredDocumentVersionInput(
            new DateOnly(2027, 1, 10),
            10_000m,
            counterparty,
            "chumonsho-2.pdf",
            "application/pdf",
            Sha256Hex(content),
            content.Length,
            TestApp.OfficeClerk.UserId,
            TestApp.OfficeClerk.Name,
            TestApp.StartTime);
    }

    private static byte[] Content(string text) => Encoding.UTF8.GetBytes(text);

    private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private static DateOnly? Date(string? text) =>
        text is null ? null : DateOnly.Parse(text, CultureInfo.InvariantCulture);

    private List<string> StoredFiles() =>
        Directory.Exists(_app.FileStoreRoot)
            ? Directory.EnumerateFiles(_app.FileStoreRoot, "*", SearchOption.AllDirectories).ToList()
            : [];

    private async Task<List<AuditLog>> AuditLogsAsync()
    {
        await using var db = _app.CreateDbContext();
        return await db.AuditLogs.AsNoTracking()
            .Where(log => log.TargetType == AuditTargetType.StoredDocument)
            .OrderBy(log => log.OccurredAt)
            .ThenBy(log => log.Id)
            .ToListAsync();
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_app.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement;
    }
}
