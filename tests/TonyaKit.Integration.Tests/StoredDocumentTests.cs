using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.Billing;
using TonyaKit.Application.Documents;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Auth;
using TonyaKit.Domain.Documents;
using TonyaKit.Infrastructure.Persistence;
using TonyaKit.Infrastructure.Persistence.Configurations;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 書類の保存(docs/phase-1.md 1-1 の手順6)。
/// 版とハッシュ値・差し替え・探す口(取引の年月日・金額・取引先)・消せないこと・監査の記録。
/// 差し替えは、経理と管理者だけで、自社の写し(請求書・納品書)は差し替えない(1-4 の受け入れの線5)。
/// 保存は、事務のアプリに入れる役ならだれでもできるので、事務(TestApp.OfficeClerk)で保存する。
/// </summary>
public sealed class StoredDocumentTests : IAsyncLifetime
{
    /// <summary>差し替えの理由(見本)。差し替えるときは、理由を1行書く。</summary>
    private const string Reason = "取引先から、金額を直した書類が届いたため";

    /// <summary>差し替えができる人(経理)。</summary>
    private static readonly Actor Accountant = new(Guid.CreateVersion7(), "経理(見本)", [UserRole.Accounting]);

    /// <summary>差し替えができる人(管理者)。</summary>
    private static readonly Actor Admin = new(Guid.CreateVersion7(), "管理者(見本)", [UserRole.Admin]);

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
        var second = Pdf("請求書 直したもの");
        var saved = await StoreAsync(Upload(StoredDocumentType.SupplierInvoice, content: first));
        _app.Clock.Advance(TimeSpan.FromHours(1));

        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 12_000m, fileName: "seikyusho-2.pdf", content: second),
            Accountant);

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        Assert.Equal(new StoredDocumentSaved(saved.Id, 2), replaced.Value);

        var detail = await Documents.FindAsync(saved.Id);
        Assert.NotNull(detail);
        Assert.Equal(StoredDocumentType.SupplierInvoice, detail.DocumentType);
        Assert.Equal([1, 2], detail.Versions.Select(version => version.Version));

        // 前の版は、そのまま(保存した人も、事務のまま)
        var previous = detail.Versions[0];
        Assert.Equal(10_000m, previous.Amount);
        Assert.Equal("chumonsho.pdf", previous.FileName);
        Assert.Equal(Sha256Hex(first), previous.Sha256);
        Assert.Equal(TestApp.StartTime, previous.StoredAt);
        Assert.Equal((TestApp.OfficeClerk.UserId, TestApp.OfficeClerk.Name), (previous.StoredByUserId, previous.StoredByName));

        // 新しい版の保存した人は、差し替えた人(経理)
        Assert.Equal(12_000m, detail.Latest.Amount);
        Assert.Equal("seikyusho-2.pdf", detail.Latest.FileName);
        Assert.Equal("application/pdf", detail.Latest.ContentType);
        Assert.Equal(Sha256Hex(second), detail.Latest.Sha256);
        Assert.Equal(TestApp.StartTime.AddHours(1), detail.Latest.StoredAt);
        Assert.Equal((Accountant.UserId, Accountant.Name), (detail.Latest.StoredByUserId, detail.Latest.StoredByName));

        // どちらの版のファイルも開ける
        Assert.Equal(first, (await Documents.OpenAsync(saved.Id, 1)).Value.Content);
        Assert.Equal(second, (await Documents.OpenAsync(saved.Id, 2)).Value.Content);
    }

    [Fact(DisplayName = "見ていた版のあとに、ほかの人が差し替えていたら、「ぶつかった」になり、何も足さない")]
    public async Task Replacing_from_an_old_version_conflicts()
    {
        var saved = await StoreAsync(Upload());

        // 監査の記録を、時刻の順に並べて確かめるので、保存と差し替えの時刻をずらす
        // (同じ時刻だと、並びが Id の乱数の部分で決まり、テストがゆらぐ)
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var replaced = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), Accountant);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        // 版1を見ていた画面から、差し替えを頼む
        var stale = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 99_999m), Admin);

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
        Assert.True(firstDocument.Replace(Guid.CreateVersion7(), VersionInput("1人目の取引先"), Reason).IsSuccess);
        Assert.True(secondDocument.Replace(Guid.CreateVersion7(), VersionInput("2人目の取引先"), Reason).IsSuccess);

        Assert.True((await first.SaveChangesAsync()).IsSuccess);
        var late = await second.SaveChangesAsync();

        Assert.Equal(ApplicationErrors.Conflict, late.Error);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.Equal([1, 2], detail!.Versions.Select(version => version.Version));
        Assert.Equal("1人目の取引先", detail.Latest.CounterpartyName);
    }

    [Theory(DisplayName = "差し替えは、経理と管理者ができる。新しい版の保存した人と、監査の記録の「だれが」は、差し替えた人")]
    [InlineData(UserRole.Accounting)]
    [InlineData(UserRole.Admin)]
    public async Task Accounting_and_admin_may_replace(string role)
    {
        var saved = await StoreAsync(Upload());
        var actor = new Actor(Guid.CreateVersion7(), "差し替える人(見本)", [role]);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));

        var replaced = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), actor);

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        var latest = (await Documents.FindAsync(saved.Id))!.Latest;
        Assert.Equal((2, actor.UserId, actor.Name), (latest.Version, latest.StoredByUserId, latest.StoredByName));
        var replace = (await AuditLogsAsync())[^1];
        Assert.Equal((AuditAction.Replace, actor.UserId, actor.Name), (replace.Action, replace.ActorUserId, replace.ActorName));
    }

    [Theory(DisplayName = "経理と管理者のほかの役(事務・営業・倉庫・取引先)と、役の無い人は、差し替えを断られ、何も足さない")]
    [InlineData(UserRole.Office)]
    [InlineData(UserRole.Sales)]
    [InlineData(UserRole.Warehouse)]
    [InlineData(UserRole.Partner)]
    [InlineData(null)]
    public async Task Other_roles_may_not_replace(string? role)
    {
        var saved = await StoreAsync(Upload());
        var actor = new Actor(Guid.CreateVersion7(), "見本の人", role is null ? [] : [role]);

        var refused = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), actor);

        Assert.Equal(ApplicationErrors.StoredDocumentReplaceNotAllowed, refused.Error);
        await AssertNothingReplacedAsync(saved.Id);
    }

    [Theory(DisplayName = "自社の写し(請求書・納品書)は、管理者でも経理でも差し替えを断られ、何も足さない。見ていた版がずれていても、「ぶつかった」より先に、差し替えないことを返す")]
    [InlineData(StoredDocumentType.Invoice, UserRole.Admin)]
    [InlineData(StoredDocumentType.DeliveryNote, UserRole.Admin)]
    [InlineData(StoredDocumentType.Invoice, UserRole.Accounting)]
    [InlineData(StoredDocumentType.DeliveryNote, UserRole.Accounting)]
    public async Task Own_copies_cannot_be_replaced(StoredDocumentType documentType, string role)
    {
        var saved = await StoreAsync(Upload(documentType));
        var actor = new Actor(Guid.CreateVersion7(), "差し替える人(見本)", [role]);

        var refused = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), actor);

        // 見ていた版がずれた頼みでも、読み込み直すよう案内する「ぶつかった」ではなく、差し替えないことを返す(読み込み直しても通らないため)
        var stale = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 2), actor);

        Assert.Equal(ApplicationErrors.StoredDocumentOwnCopyNotReplaceable, refused.Error);
        Assert.Equal(ApplicationErrors.StoredDocumentOwnCopyNotReplaceable, stale.Error);
        await AssertNothingReplacedAsync(saved.Id);
    }

    [Fact(DisplayName = "請求書を出したときに入れた写しも、管理者は差し替えられない")]
    public async Task Issued_invoice_copy_cannot_be_replaced()
    {
        // 得意先C(都度請求)に出荷して、その売上の請求書を出す(写しは、発行と同じ作業のまとまりで入る)
        var saleId = await _app.ShipNewAsync("C0003", ("P0001", 24));
        var issued = await _app.Invoices.IssuePerSaleAsync(new PerSaleInvoiceRequest(saleId), TestApp.OfficeClerk);
        Assert.True(issued.IsSuccess, issued.Error?.Message);
        var copyId = (await _app.Invoices.FindAsync(issued.Value.Id))!.CopyDocumentId;
        var before = (await Documents.FindAsync(copyId))!;
        Assert.Equal(StoredDocumentType.Invoice, before.DocumentType);

        var refused = await Documents.ReplaceAsync(Replacement(copyId, expectedVersion: 1), Admin);

        Assert.Equal(ApplicationErrors.StoredDocumentOwnCopyNotReplaceable, refused.Error);
        Assert.Equal(before.Versions, (await Documents.FindAsync(copyId))!.Versions);
        await AssertNothingReplacedAsync(copyId);
    }

    [Fact(DisplayName = "差し替えの理由は、前後の空白を除いて、版といっしょに残る(DBの列 replace_reason)。版1の理由は空")]
    public async Task Replace_reason_is_kept_with_the_version()
    {
        var saved = await StoreAsync(Upload());
        _app.Clock.Advance(TimeSpan.FromMinutes(1));

        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, reason: "  得意先から、日付を直した注文書が届いたため\u3000"), Admin);

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.Equal([null, "得意先から、日付を直した注文書が届いたため"], detail!.Versions.Select(version => version.ReplaceReason));

        // 探した結果(いちばん新しい版)にも出る
        var found = Assert.Single(await SearchAsync(new StoredDocumentSearch()));
        Assert.Equal("得意先から、日付を直した注文書が届いたため", found.Latest.ReplaceReason);

        // DBの列にも、前後の空白を除いた理由が入る(版1は空)
        Assert.Equal(
            ["1 null", "2 得意先から、日付を直した注文書が届いたため"],
            await _app.QueryStringsAsync(
                "SELECT version::text || ' ' || coalesce(replace_reason, 'null') FROM stored_document_versions ORDER BY version"));
    }

    [Fact(DisplayName = "差し替えの理由は、200文字ちょうどまで残せる")]
    public async Task Replace_reason_of_200_characters_is_kept()
    {
        var saved = await StoreAsync(Upload());
        var longest = new string('理', StoredDocumentVersion.ReplaceReasonMaxLength);

        var replaced = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1, reason: longest), Accountant);

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        Assert.Equal(longest, (await Documents.FindAsync(saved.Id))!.Latest.ReplaceReason);
    }

    public static TheoryData<string, string?, Error> InvalidReasons => new()
    {
        { "理由が無い", null, DocumentErrors.ReplaceReasonRequired },
        { "理由が空", "", DocumentErrors.ReplaceReasonRequired },
        { "空白だけ", " \u3000 ", DocumentErrors.ReplaceReasonRequired },
        { "201文字", new string('理', StoredDocumentVersion.ReplaceReasonMaxLength + 1), DocumentErrors.ReplaceReasonTooLong },
        { "改行(LF)を含む", "日付を直した\n注文書が届いたため", DocumentErrors.ReplaceReasonHasLineBreak },
        { "改行(CR)を含む", "日付を直した\r注文書が届いたため", DocumentErrors.ReplaceReasonHasLineBreak },
    };

    [Theory(DisplayName = "差し替えの理由が無い・空白だけ・201文字・改行を含むと、管理者でも断られ、何も足さない")]
    [MemberData(nameof(InvalidReasons))]
    public async Task Invalid_reason_is_rejected(string because, string? reason, Error expected)
    {
        var saved = await StoreAsync(Upload());

        var refused = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1, reason: reason), Admin);

        Assert.True(refused.IsFailure, because);
        Assert.Equal(expected, refused.Error);
        await AssertNothingReplacedAsync(saved.Id);
    }

    [Theory(DisplayName = "DBの側でも、差し替えの理由は、版1には無く、版2からは必ずある(空の文字も断る)")]
    [InlineData(2, "NULL")]
    [InlineData(2, "''")]
    [InlineData(1, "'取引先から、書類が届き直したため'")]
    public async Task Database_keeps_replace_reason_with_replaced_versions_only(int version, string reason)
    {
        var saved = await StoreAsync(Upload());
        var before = await Documents.FindAsync(saved.Id);

        // 版1に理由を付けた行は、同じ版の番号の索引より先に、CHECK が断る
        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => _app.ExecuteAsync(InsertVersionSql(saved.Id, version, reason)));

        Assert.Equal(StoredDocumentVersionConfiguration.ReplaceReasonCheckName, exception.ConstraintName);
        Assert.Equal(before!.Versions, (await Documents.FindAsync(saved.Id))!.Versions);
    }

    [Fact(DisplayName = "差し替えの理由をDBでも守るマイグレーションは、差し替えた版のあるDBにも当たる。戻すと CHECK が消え、当て直すと戻り、そのあとも差し替えられる")]
    public async Task Replace_reason_check_migration_can_be_rolled_back_and_reapplied()
    {
        var saved = await StoreAsync(Upload());
        var replaced = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), Accountant);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        await MigrateToBeforeAsync("_RequireStoredDocumentReplaceReason");

        Assert.Empty(await ReplaceReasonChecksAsync());

        var prepared = await _app.PrepareDatabaseAsync();

        Assert.Contains(
            prepared.AppliedMigrations, name => name.EndsWith("_RequireStoredDocumentReplaceReason", StringComparison.Ordinal));
        Assert.Equal([StoredDocumentVersionConfiguration.ReplaceReasonCheckName], await ReplaceReasonChecksAsync());
        var again = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 2), Admin);
        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(
            [null, Reason, Reason],
            (await Documents.FindAsync(saved.Id))!.Versions.Select(version => version.ReplaceReason));
    }

    [Fact(DisplayName = "理由の無い版2が残るDB(手で SQL を打ったもの)では、差し替えの理由をDBでも守るマイグレーションが止まり、当たらない")]
    public async Task Replace_reason_check_migration_stops_on_a_version_without_reason()
    {
        var saved = await StoreAsync(Upload());
        await MigrateToBeforeAsync("_RequireStoredDocumentReplaceReason");
        await _app.ExecuteAsync(InsertVersionSql(saved.Id, version: 2, reason: "NULL"));

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.PrepareDatabaseAsync());

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, StoredDocumentVersionConfiguration.ReplaceReasonCheckName),
            (exception.SqlState, exception.ConstraintName));
        Assert.Empty(await ReplaceReasonChecksAsync());
        await using var db = _app.CreateDbContext();
        Assert.Contains(
            await db.Database.GetPendingMigrationsAsync(),
            name => name.EndsWith("_RequireStoredDocumentReplaceReason", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "差し替えたあとに、理由の列を足す前まで戻した(Down で理由の列を消した)DB も、上げ直すと、差し替えの理由をDBでも守るマイグレーションが止まる(理由は空のまま戻り、足すだけの表なので、埋め直せない)")]
    public async Task Replace_reason_check_migration_stops_after_the_reason_column_was_rolled_back()
    {
        var saved = await StoreAsync(Upload());
        var replaced = await Documents.ReplaceAsync(Replacement(saved.Id, expectedVersion: 1), Accountant);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        await MigrateToBeforeAsync("_AddStoredDocumentReplaceReason");

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.PrepareDatabaseAsync());

        Assert.Equal(
            (PostgresErrorCodes.CheckViolation, StoredDocumentVersionConfiguration.ReplaceReasonCheckName),
            (exception.SqlState, exception.ConstraintName));
        Assert.Equal(
            ["1 null", "2 null"],
            await _app.QueryStringsAsync(
                "SELECT version::text || ' ' || coalesce(replace_reason, 'null') FROM stored_document_versions ORDER BY version"));
        var refill = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(
            $"UPDATE stored_document_versions SET replace_reason = '{Reason}' WHERE version > 1"));
        Assert.Contains("足すだけの表", refill.MessageText);
    }

    [Fact(DisplayName = "入力のまちがいでは、書類も、監査の記録も、ファイルも残さない")]
    public async Task Invalid_input_leaves_nothing()
    {
        var failed = await Documents.StoreAsync(Upload(counterparty: "  "), TestApp.OfficeClerk);

        Assert.Equal(DocumentErrors.CounterpartyRequired, failed.Error);
        Assert.Empty(await SearchAsync(new StoredDocumentSearch()));
        Assert.Empty(await AuditLogsAsync());
        Assert.Empty(StoredFiles());
    }

    [Fact(DisplayName = "差し替えの入力のまちがい(ファイル名の NUL など、使えない文字を含む)では、例外にならず、版は増えない")]
    public async Task Invalid_replacement_adds_no_version()
    {
        var saved = await StoreAsync(Upload());

        var failed = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 0.5m), Accountant);

        // ファイル名の NUL は、DB が受け取らない(保存のところで例外になる)ので、DB に届く前に、入力のまちがいとして断る
        var nul = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, fileName: $"chumonsho{(char)0}-2.pdf"), Accountant);

        Assert.Equal(DocumentErrors.InvalidAmount, failed.Error);
        Assert.Equal(DocumentErrors.FileNameHasInvalidCharacter, nul.Error);
        await AssertNothingReplacedAsync(saved.Id);
    }

    public static TheoryData<string, string, byte[]> UnsupportedReplacements => new()
    {
        { "HTML", "chumonsho.html", Content("<!DOCTYPE html><html><body><script>alert(1)</script></body></html>") },
        { "名前だけ PDF の HTML", "chumonsho.pdf", Content("<html><body><script>alert(1)</script></body></html>") },
        { "名前だけ PDF で、中に PDF の印を書いた HTML", "chumonsho.pdf", Content("<html><body>%PDF-1.7<script>alert(1)</script></body></html>") },
        { "名前だけ画像の SVG", "scan.png", Content("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>") },
        { "ただの文字", "chumonsho.pdf", Content("注文書です") },
        { "前に空白のある PDF", "chumonsho.pdf", Content(" %PDF-1.7\n") },
        { "空のファイル", "chumonsho.pdf", [] },
    };

    [Theory(DisplayName = "差し替えの新しい中身が、PDF でも画像(PNG・JPEG)でもなければ(HTML・名前だけ PDF や画像の HTML と SVG・ただの文字・空)、管理者でも断られ、何も足さない")]
    [MemberData(nameof(UnsupportedReplacements))]
    public async Task Replacement_must_be_pdf_or_image(string because, string fileName, byte[] content)
    {
        var saved = await StoreAsync(Upload());

        var refused = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, fileName: fileName, content: content), Admin);

        Assert.Equal((because, DocumentErrors.UnsupportedContentType), (because, refused.Error));
        Assert.Equal("PDFか画像(PNG・JPEG)を選んでください。", refused.Error!.Message);
        await AssertNothingReplacedAsync(saved.Id);
    }

    public static TheoryData<string, byte[], string> SupportedReplacements => new()
    {
        { "scan.png", Pdf("名前は画像の PDF"), "application/pdf" },
        { "chumonsho.pdf", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D], "image/png" },
        { "chumonsho.pdf", [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46], "image/jpeg" },
    };

    [Theory(DisplayName = "差し替えの新しい中身が PDF・PNG・JPEG なら通る。版に残す中身の種類は、ファイル名によらず、中身の頭のバイトで決めたもの(開くときも、監査の記録も)")]
    [MemberData(nameof(SupportedReplacements))]
    public async Task Replacement_content_type_comes_from_the_content(string fileName, byte[] content, string expected)
    {
        var saved = await StoreAsync(Upload());

        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, fileName: fileName, content: content), Accountant);

        Assert.True(replaced.IsSuccess, replaced.Error?.Message);
        var detail = await Documents.FindAsync(saved.Id);
        Assert.Equal((fileName, expected), (detail!.Latest.FileName, detail.Latest.ContentType));
        var opened = await Documents.OpenAsync(saved.Id, 2);
        Assert.True(opened.IsSuccess, opened.Error?.Message);
        Assert.Equal(expected, opened.Value.ContentType);
        Assert.Equal(content, opened.Value.Content);
        var replace = (await AuditLogsAsync()).Single(log => log.Action == AuditAction.Replace);
        Assert.Equal(expected, Json(replace.After).GetProperty("ContentType").GetString());
    }

    [Fact(DisplayName = "無い書類・無い版は、差し替えられない・開けない")]
    public async Task Missing_document_cannot_be_replaced_or_opened()
    {
        var missing = Guid.CreateVersion7();

        Assert.Null(await Documents.FindAsync(missing));
        Assert.Equal(
            ApplicationErrors.StoredDocumentNotFound,
            (await Documents.ReplaceAsync(Replacement(missing, expectedVersion: 1), Accountant)).Error);
        Assert.Equal(ApplicationErrors.StoredDocumentNotFound, (await Documents.OpenAsync(missing, 1)).Error);

        // 差し替えられない人には、書類があるかどうかより先に、役で断る
        Assert.Equal(
            ApplicationErrors.StoredDocumentReplaceNotAllowed,
            (await Documents.ReplaceAsync(Replacement(missing, expectedVersion: 1), TestApp.OfficeClerk)).Error);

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
    [InlineData("2027-01-20", "2027-01-20", null, null, null, "B")]
    [InlineData(null, null, 8_800, 8_800, null, "C")]
    public async Task Search_by_date_amount_and_counterparty(
        string? dateFrom, string? dateTo, int? amountFrom, int? amountTo, string? counterparty, string expected)
    {
        var samples = await StoreSearchSamplesAsync();

        var found = await SearchAsync(new StoredDocumentSearch(
            Date(dateFrom), Date(dateTo), amountFrom, amountTo, counterparty));

        // 取引の年月日の順に出る
        var names = expected.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(names.Select(name => samples[name]), found.Select(document => document.Id));
    }

    [Theory(DisplayName = "書類の種類でも探せ、ほかの条件と組み合わせられる")]
    [InlineData(StoredDocumentType.OrderDocument, null, null, null, "A,D")]
    [InlineData(StoredDocumentType.SupplierInvoice, null, null, null, "B")]
    [InlineData(StoredDocumentType.Invoice, null, null, null, "C")]
    [InlineData(StoredDocumentType.DeliveryNote, null, null, null, "")]
    [InlineData(StoredDocumentType.OrderDocument, "2027-01-01", "2027-01-31", null, "A")]
    [InlineData(StoredDocumentType.OrderDocument, null, null, "架空商店", "A")]
    [InlineData(StoredDocumentType.Invoice, null, null, "架空商店", "C")]
    [InlineData(StoredDocumentType.SupplierInvoice, "2027-02-01", "2027-02-28", null, "")]
    public async Task Search_by_document_type(
        StoredDocumentType documentType, string? dateFrom, string? dateTo, string? counterparty, string expected)
    {
        var samples = await StoreSearchSamplesAsync();

        var found = await SearchAsync(new StoredDocumentSearch(
            Date(dateFrom), Date(dateTo), Counterparty: counterparty, DocumentType: documentType));

        var names = expected.Split(',', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(names.Select(name => samples[name]), found.Select(document => document.Id));
        Assert.All(found, document => Assert.Equal(documentType, document.DocumentType));
    }

    [Theory(DisplayName = "範囲の始まりが終わりより後(取引の年月日・金額)なら、探さずに、入力のまちがいを返す(両方なら、取引の年月日のほう)")]
    [InlineData("2027-01-31", "2027-01-01", null, null, "取引の年月日")]
    [InlineData("2027-01-11", "2027-01-10", null, null, "取引の年月日")]
    [InlineData(null, null, 10_000, 9_999, "金額")]
    [InlineData(null, null, 0, -1, "金額")]
    [InlineData("2027-01-31", "2027-01-01", 10_000, 9_999, "取引の年月日")]
    public async Task Reversed_ranges_are_refused(
        string? dateFrom, string? dateTo, int? amountFrom, int? amountTo, string reversed)
    {
        await StoreSearchSamplesAsync();

        var refused = await Documents.SearchAsync(new StoredDocumentSearch(
            Date(dateFrom), Date(dateTo), amountFrom, amountTo));

        Assert.Equal(
            reversed == "金額"
                ? ApplicationErrors.StoredDocumentSearchAmountRangeReversed
                : ApplicationErrors.StoredDocumentSearchDateRangeReversed,
            refused.Error);
        Assert.StartsWith($"{reversed}の範囲は、", refused.Error!.Message);
    }

    [Fact(DisplayName = "探すときは、それぞれの書類の、いちばん新しい版の項目と比べる")]
    public async Task Search_uses_the_latest_version()
    {
        var saved = await StoreAsync(Upload(amount: 10_000m));
        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 30_000m), Accountant);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        Assert.Empty(await SearchAsync(new StoredDocumentSearch(AmountFrom: 10_000m, AmountTo: 10_000m)));
        var found = Assert.Single(await SearchAsync(new StoredDocumentSearch(AmountFrom: 30_000m, AmountTo: 30_000m)));
        Assert.Equal(saved.Id, found.Id);
        Assert.Equal(2, found.Latest.Version);
        Assert.Equal(30_000m, found.Latest.Amount);

        // 版が2つあっても、1つの書類として1回だけ出る
        Assert.Single(await SearchAsync(new StoredDocumentSearch()));
    }

    [Fact(DisplayName = "取引先の % と _ は、ふつうの文字として探す")]
    public async Task Counterparty_wildcards_are_plain_characters()
    {
        var percent = await StoreAsync(Upload(counterparty: "100%商店"));
        await StoreAsync(Upload(counterparty: "架空商店"));

        var found = Assert.Single(await SearchAsync(new StoredDocumentSearch(Counterparty: "%")));
        Assert.Equal(percent.Id, found.Id);
        Assert.Empty(await SearchAsync(new StoredDocumentSearch(Counterparty: "_")));
    }

    [Fact(DisplayName = "保存と差し替えが、監査の記録に、だれが・いつ・前と後つきで残る")]
    public async Task Store_and_replace_are_recorded_in_the_audit_log()
    {
        var first = Content("はじめのもの");
        var second = Pdf("差し替えたもの");
        var saved = await StoreAsync(Upload(content: first));
        _app.Clock.Advance(TimeSpan.FromMinutes(10));
        var replaced = await Documents.ReplaceAsync(
            Replacement(saved.Id, expectedVersion: 1, amount: 11_000m, content: second), Admin);
        Assert.True(replaced.IsSuccess, replaced.Error?.Message);

        var logs = await AuditLogsAsync();
        Assert.Equal(2, logs.Count);
        Assert.All(logs, log =>
        {
            Assert.Equal(AuditTargetType.StoredDocument, log.TargetType);
            Assert.Equal(saved.Id, log.TargetId);
            Assert.Null(log.TargetNumber);
        });

        // 保存したのは事務、差し替えたのは管理者
        Assert.Equal(
            [(TestApp.OfficeClerk.UserId, TestApp.OfficeClerk.Name), (Admin.UserId, Admin.Name)],
            logs.Select(log => (log.ActorUserId, log.ActorName)));

        var store = logs[0];
        Assert.Equal(AuditAction.Store, store.Action);
        Assert.Equal(TestApp.StartTime, store.OccurredAt);
        Assert.Null(store.Before);
        var stored = Json(store.After);
        Assert.Equal("OrderDocument", stored.GetProperty("DocumentType").GetString());
        Assert.Equal(1, stored.GetProperty("Version").GetInt32());
        Assert.Equal(10_000m, stored.GetProperty("Amount").GetDecimal());
        Assert.Equal(Sha256Hex(first), stored.GetProperty("Sha256").GetString());
        Assert.Equal(JsonValueKind.Null, stored.GetProperty("ReplaceReason").ValueKind);

        // 差し替えの理由は、後(新しい版)の中身に入る。前(版1)は、差し替えではないので空
        var replace = logs[1];
        Assert.Equal(AuditAction.Replace, replace.Action);
        Assert.Equal(TestApp.StartTime.AddMinutes(10), replace.OccurredAt);
        var before = Json(replace.Before);
        var after = Json(replace.After);
        Assert.Equal(1, before.GetProperty("Version").GetInt32());
        Assert.Equal(10_000m, before.GetProperty("Amount").GetDecimal());
        Assert.Equal(Sha256Hex(first), before.GetProperty("Sha256").GetString());
        Assert.Equal(JsonValueKind.Null, before.GetProperty("ReplaceReason").ValueKind);
        Assert.Equal(2, after.GetProperty("Version").GetInt32());
        Assert.Equal(11_000m, after.GetProperty("Amount").GetDecimal());
        Assert.Equal(Sha256Hex(second), after.GetProperty("Sha256").GetString());
        Assert.Equal(Reason, after.GetProperty("ReplaceReason").GetString());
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

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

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
        // (作業のまとまりを作る前に読む。作ったあとは、トランザクションの外の読み出しを、見張りが止める)
        var db = _app.CreateDbContext();
        var document = await db.StoredDocuments.SingleAsync();
        await using var unitOfWork = new EfUnitOfWork(db);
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
        // 保存の順と、取引の年月日の順を、わざと変えておく。種類は、注文書(A・D)・仕入先の請求書(B)・請求書(C)
        var d = await StoreAsync(Upload(transactionDate: new(2027, 2, 15), amount: 120_000m, counterparty: "そらいろ食品"));
        var b = await StoreAsync(Upload(
            StoredDocumentType.SupplierInvoice, transactionDate: new(2027, 1, 20), amount: 55_000m, counterparty: "みなも物産"));
        var c = await StoreAsync(Upload(
            StoredDocumentType.Invoice, transactionDate: new(2027, 2, 5), amount: 8_800m, counterparty: "架空商店 本店"));
        var a = await StoreAsync(Upload(transactionDate: new(2027, 1, 10), amount: 10_000m, counterparty: "架空商店"));

        return new Dictionary<string, Guid> { ["A"] = a.Id, ["B"] = b.Id, ["C"] = c.Id, ["D"] = d.Id };
    }

    /// <summary>探して、探せたこと(入力のまちがいでないこと)を確かめ、当たった書類を返す。</summary>
    private async Task<IReadOnlyList<StoredDocumentSummary>> SearchAsync(StoredDocumentSearch search)
    {
        var found = await Documents.SearchAsync(search);
        Assert.True(found.IsSuccess, found.Error?.Message);
        return found.Value;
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
        byte[]? content = null,
        string? reason = Reason) => new(
        documentId,
        expectedVersion,
        new DateOnly(2027, 1, 10),
        amount,
        "架空商店",
        fileName,
        content ?? Pdf($"差し替えた書類 {Guid.NewGuid()}"),
        reason);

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

    /// <summary>
    /// 書類の版1の行を写して、版の番号と差し替えの理由(SQL の値。例:<c>NULL</c>・<c>''</c>)だけを変えて足す SQL
    /// (Domain を通らずに版を足すときに使う)。
    /// </summary>
    private static string InsertVersionSql(Guid documentId, int version, string reason) =>
        $"""
        INSERT INTO stored_document_versions (
            id, stored_document_id, version, transaction_date, amount, counterparty_name, file_name, content_type,
            sha256, size, stored_by_user_id, stored_by_name, stored_at, replace_reason)
        SELECT gen_random_uuid(), stored_document_id, {version}, transaction_date, amount, counterparty_name, file_name,
            content_type, sha256, size, stored_by_user_id, stored_by_name, stored_at + interval '1 minute', {reason}
        FROM stored_document_versions
        WHERE stored_document_id = '{documentId}' AND version = 1
        """;

    /// <summary>名前がこれで終わるマイグレーションの、1つ前まで戻す。</summary>
    private async Task MigrateToBeforeAsync(string migrationSuffix)
    {
        await using var db = _app.CreateDbContext();
        var migrations = db.Database.GetMigrations().ToList();
        var previous = migrations[migrations.FindIndex(name => name.EndsWith(migrationSuffix, StringComparison.Ordinal)) - 1];
        await db.GetService<IMigrator>().MigrateAsync(previous);
    }

    /// <summary>DBにある、差し替えの理由の CHECK(あれば、その名前)。</summary>
    private Task<List<string>> ReplaceReasonChecksAsync() => _app.QueryStringsAsync(
        "SELECT conname::text FROM pg_constraint"
        + $" WHERE conrelid = 'stored_document_versions'::regclass AND conname = '{StoredDocumentVersionConfiguration.ReplaceReasonCheckName}'");

    private static byte[] Content(string text) => Encoding.UTF8.GetBytes(text);

    /// <summary>PDF の印(%PDF-)で始まる中身(差し替えは、PDF か画像だけを受け取るため)。</summary>
    private static byte[] Pdf(string text) => Content($"%PDF-1.7\n{text}");

    private static string Sha256Hex(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private static DateOnly? Date(string? text) =>
        text is null ? null : DateOnly.Parse(text, CultureInfo.InvariantCulture);

    private List<string> StoredFiles() =>
        Directory.Exists(_app.FileStoreRoot)
            ? Directory.EnumerateFiles(_app.FileStoreRoot, "*", SearchOption.AllDirectories).ToList()
            : [];

    /// <summary>断られた差し替えのあと:版は1つのまま、監査の記録は保存の1つだけ、置き場所のファイルも保存したときの1つだけ。</summary>
    private async Task AssertNothingReplacedAsync(Guid documentId)
    {
        Assert.Equal([1], (await Documents.FindAsync(documentId))!.Versions.Select(version => version.Version));
        Assert.Equal([AuditAction.Store], (await AuditLogsAsync()).Select(log => log.Action));
        Assert.Single(StoredFiles());
    }

    private async Task<List<AuditLog>> AuditLogsAsync()
    {
        await using var db = _app.CreateDbContext();
        return await db.AuditLogs.AsNoTracking()
            .Where(log => log.TargetType == AuditTargetType.StoredDocument)
            .OrderBy(log => log.OccurredAt)
            .ThenBy(log => log.Id)
            .ToListAsync();
    }

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement;
    }
}
