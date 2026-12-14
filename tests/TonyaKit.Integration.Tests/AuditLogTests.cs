using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TonyaKit.Application;
using TonyaKit.Application.MasterData;
using TonyaKit.Application.Sales;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Infrastructure.Persistence;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 監査の記録(docs/phase-1.md 1-1 の手順5)。
/// だれが・いつ・何に・何をした・前と後を、業務の変更と同じ作業のまとまりで書く。足すだけで、DBに直接つないでも消せない。
/// </summary>
public sealed class AuditLogTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    private CompanySettingsService Settings => _app.Get<CompanySettingsService>();

    public Task InitializeAsync() => _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "会社の設定の変更が、だれが・いつ・前と後つきで残る")]
    public async Task Company_settings_change_is_recorded_with_before_and_after()
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);
        _app.Clock.Advance(TimeSpan.FromMinutes(5));

        var saved = await Settings.SaveAsync(
            new CompanySettingsUpdate(
                opened.Version, "株式会社みなも商事", opened.Address, opened.Phone, opened.RegistrationNumber, RoundingMode.Ceiling),
            CompanySettingsTests.Admin);
        Assert.True(saved.IsSuccess, saved.Error?.Message);

        var log = Assert.Single(await LogsAsync());
        Assert.Equal(CompanySettingsTests.Admin.UserId, log.ActorUserId);
        Assert.Equal("管理者(見本)", log.ActorName);
        Assert.Equal(TestApp.StartTime.AddMinutes(5), log.OccurredAt);
        Assert.Equal(AuditTargetType.CompanySettings, log.TargetType);
        Assert.Null(log.TargetNumber);
        Assert.Equal(AuditAction.Update, log.Action);

        var before = Json(log.Before);
        var after = Json(log.After);
        Assert.Equal("株式会社みなも商会", before.GetProperty("CompanyName").GetString());
        Assert.Equal("Floor", before.GetProperty("RoundingMode").GetString());
        Assert.Equal("株式会社みなも商事", after.GetProperty("CompanyName").GetString());
        Assert.Equal("Ceiling", after.GetProperty("RoundingMode").GetString());
        Assert.Equal("T0000000000001", after.GetProperty("RegistrationNumber").GetString());
    }

    [Fact(DisplayName = "会社の設定を初めて作ったときは、前のない「作成」として残る")]
    public async Task Creating_company_settings_is_recorded_without_before()
    {
        await using var production = new TestApp(environmentName: "Production");
        await production.PrepareDatabaseAsync();

        var created = await production.Get<CompanySettingsService>().SaveAsync(
            new CompanySettingsUpdate(null, "株式会社みなも商会", null, null, null, RoundingMode.Floor), CompanySettingsTests.Admin);
        Assert.True(created.IsSuccess, created.Error?.Message);

        await using var db = production.CreateDbContext();
        var log = Assert.Single(await db.AuditLogs.ToListAsync());
        Assert.Equal(AuditAction.Create, log.Action);
        Assert.Null(log.Before);
        Assert.Equal("株式会社みなも商会", Json(log.After).GetProperty("CompanyName").GetString());
    }

    [Fact(DisplayName = "通らなかった変更(管理者でない・ぶつかった・決まりに反する)は、記録も残らない")]
    public async Task Failed_changes_leave_no_record()
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);
        var update = new CompanySettingsUpdate(
            opened.Version, "株式会社みなも商事", opened.Address, opened.Phone, opened.RegistrationNumber, opened.RoundingMode);

        var notAdmin = await Settings.SaveAsync(update, TestApp.OfficeClerk);
        var invalid = await Settings.SaveAsync(update with { RegistrationNumber = "T123" }, CompanySettingsTests.Admin);
        var stale = await Settings.SaveAsync(update with { Version = new RowVersion(opened.Version.Value + 1) }, CompanySettingsTests.Admin);

        Assert.True(notAdmin.IsFailure);
        Assert.True(invalid.IsFailure);
        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
        Assert.Empty(await LogsAsync());
    }

    [Fact(DisplayName = "受注の確定が、受注の番号と、前(下書き)と後(確定)つきで残る。下書きの保存は残らない")]
    public async Task Sales_order_confirmation_is_recorded()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24), ("P0008", 6));
        Assert.Empty(await LogsAsync());

        var confirmed = await _app.ConfirmAsync(id);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        var log = Assert.Single(await LogsAsync());
        Assert.Equal(AuditTargetType.SalesOrder, log.TargetType);
        Assert.Equal(id, log.TargetId);
        Assert.Equal(order.Number, log.TargetNumber);
        Assert.Equal(AuditAction.Confirm, log.Action);
        Assert.Equal(TestApp.OfficeClerk.UserId, log.ActorUserId);
        Assert.Equal("Draft", Json(log.Before).GetProperty("Status").GetString());

        var after = Json(log.After);
        Assert.Equal("Confirmed", after.GetProperty("Status").GetString());
        var lines = after.GetProperty("Lines").EnumerateArray().ToList();
        Assert.Equal([24, 6], lines.Select(line => line.GetProperty("Quantity").GetInt32()));
        Assert.Equal(89.50m, lines[0].GetProperty("UnitPrice").GetDecimal());
    }

    [Fact(DisplayName = "出荷の確定が、出荷の番号と、前(出荷待ち)と後(出荷済み・出荷日)つきで残る")]
    public async Task Shipment_confirmation_is_recorded()
    {
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0001", ("P0001", 24)));
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());

        var shipped = await _app.ConfirmShipmentAsync(pending.Id);
        Assert.True(shipped.IsSuccess, shipped.Error?.Message);

        var log = Assert.Single(await LogsAsync(), log => log.TargetType == AuditTargetType.Shipment);
        Assert.Equal(pending.Id, log.TargetId);
        Assert.Equal(pending.Number, log.TargetNumber);
        Assert.Equal(AuditAction.Confirm, log.Action);
        Assert.Equal(TestApp.WarehouseWorker.UserId, log.ActorUserId);
        Assert.Equal("倉庫(見本)", log.ActorName);
        Assert.Equal("Pending", Json(log.Before).GetProperty("Status").GetString());
        Assert.Equal(JsonValueKind.Null, Json(log.Before).GetProperty("ShippedOn").ValueKind);
        Assert.Equal("Shipped", Json(log.After).GetProperty("Status").GetString());
        Assert.Equal("2026-01-05", Json(log.After).GetProperty("ShippedOn").GetString());
    }

    [Fact(DisplayName = "記録が書けなければ、業務の変更も通らない(同じ作業のまとまり)")]
    public async Task Business_change_fails_when_the_record_cannot_be_written()
    {
        var opened = await Settings.FindAsync();
        Assert.NotNull(opened);

        // 監査の記録を書けないようにする(このテストのDBだけ)
        await _app.ExecuteAsync(
            """
            CREATE FUNCTION test_reject_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'テストのために、記録を書けなくしています。'; END; $$;
            CREATE TRIGGER test_reject_insert BEFORE INSERT ON audit_logs
                FOR EACH ROW EXECUTE FUNCTION test_reject_insert();
            """);

        await Assert.ThrowsAsync<DbUpdateException>(() => Settings.SaveAsync(
            new CompanySettingsUpdate(
                opened.Version, "株式会社みなも商事", opened.Address, opened.Phone, opened.RegistrationNumber, opened.RoundingMode),
            CompanySettingsTests.Admin));

        // 会社の設定は、変わっていない
        Assert.Equal(opened, await Settings.FindAsync());
    }

    [Theory(DisplayName = "DBに直接つないでも、監査の記録は書き換えられない・消せない")]
    [InlineData("UPDATE audit_logs SET actor_name = '別の人'")]
    [InlineData("UPDATE audit_logs SET after = '{}'::jsonb")]
    [InlineData("DELETE FROM audit_logs")]
    [InlineData("TRUNCATE audit_logs")]
    public async Task Records_cannot_be_changed_or_deleted_in_the_database(string sql)
    {
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0001", ("P0001", 24)));
        var before = Assert.Single(await LogsAsync());

        var exception = await Assert.ThrowsAsync<PostgresException>(() => _app.ExecuteAsync(sql));

        Assert.Contains("足すだけの表", exception.MessageText);
        var after = Assert.Single(await LogsAsync());
        Assert.Equal(before.ActorName, after.ActorName);
        Assert.Equal(before.After, after.After);
    }

    [Theory(DisplayName = "作業のまとまりの中で記録を書き換え・消そうとしても、保存の前に止まる(トリガーの手前の守り)")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unit_of_work_refuses_to_change_records(bool delete)
    {
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0001", ("P0001", 24)));

        // 記録の口(IAuditLogRepository)には、足す操作しか無い。ここでは、中の DbContext をじかに使って、まちがいを作る
        // (作業のまとまりを作る前に読む。作ったあとは、トランザクションの外の読み出しを、見張りが止める)
        var db = _app.CreateDbContext();
        var log = await db.AuditLogs.SingleAsync();
        await using var unitOfWork = new EfUnitOfWork(db);
        if (delete)
        {
            db.AuditLogs.Remove(log);
        }
        else
        {
            db.Entry(log).Property(entry => entry.ActorName).CurrentValue = "別の人";
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => unitOfWork.SaveChangesAsync());

        Assert.Contains("足すだけ", exception.Message);
        Assert.Equal("事務(見本)", Assert.Single(await LogsAsync()).ActorName);
    }

    [Fact(DisplayName = "対象の種類と操作は、名前で残すので、どの名前も、DBの列の長さに収まる(種類や操作を足したときの見落としを見つける)")]
    public async Task Every_target_type_and_action_name_fits_its_column()
    {
        var lengths = await _app.QueryStringsAsync(
            """
            SELECT column_name || ':' || character_maximum_length
            FROM information_schema.columns
            WHERE table_name = 'audit_logs' AND column_name IN ('target_type', 'action')
            ORDER BY column_name
            """);
        Assert.Equal(["action:30", "target_type:30"], lengths);

        Assert.All(Enum.GetNames<AuditTargetType>(), name => Assert.InRange(name.Length, 1, 30));
        Assert.All(Enum.GetNames<AuditAction>(), name => Assert.InRange(name.Length, 1, 30));
    }

    private async Task<List<AuditLog>> LogsAsync()
    {
        await using var db = _app.CreateDbContext();
        return await db.AuditLogs.AsNoTracking().OrderBy(log => log.OccurredAt).ThenBy(log => log.Id).ToListAsync();
    }

    private static JsonElement Json(string? json)
    {
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement;
    }
}
