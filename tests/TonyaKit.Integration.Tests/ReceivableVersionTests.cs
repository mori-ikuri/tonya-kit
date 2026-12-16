using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TonyaKit.Application;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 売掛の版の行(得意先ごとに1行)と、作業のまとまりの「進める」口。
/// 入金の登録と、請求書の取り消し・出し直しが、同じ作業のまとまりで進める(その重なりのテストは、CustomerPaymentTests)。
/// ここでは、口だけを使って、行の足され方と、DBの断り方の2つの道
/// (行がまだ無い = 主キーの重なり/もうある = 同じ行の書き換え)を確かめる。
/// </summary>
public sealed class ReceivableVersionTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    private IUnitOfWorkFactory Factory => _app.Get<IUnitOfWorkFactory>();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "売掛の版の行は、はじめて進めたときに足され(マイグレーションでは入れない)、そのあとは、同じ行が進む。同じ作業のまとまりで2度進めても、行は1つ。保存しなければ、進まない")]
    public async Task Row_is_added_on_the_first_advance_and_advanced_afterwards()
    {
        var customerId = await _app.CustomerIdAsync("C0001");
        Assert.Empty(await VersionRowsAsync());

        // 行がまだ無い:2度めは、足したばかりの(まだ保存していない)行を進める
        await using (var unitOfWork = Factory.Begin())
        {
            await unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(customerId);
            await unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(customerId);
            Assert.True((await unitOfWork.SaveChangesAsync()).IsSuccess);
        }

        Assert.Equal(["C0001:2"], await VersionRowsAsync());

        // 行がもうある:同じ行を進める
        await AdvanceAndSaveAsync(customerId);
        Assert.Equal(["C0001:3"], await VersionRowsAsync());

        // 保存しなかった作業のまとまりは、進めたことにならない
        await using (var unitOfWork = Factory.Begin())
        {
            await unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(customerId);
        }

        Assert.Equal(["C0001:3"], await VersionRowsAsync());
    }

    [Theory(DisplayName = "同じ得意先の売掛の版を、2つの作業のまとまりが同じ時に進めると、あとから保存したほうが「ぶつかった」になる(行をはじめて作るときも、もうあるときも)。別の得意先の版は、同じ時に進めても通る")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Concurrent_advances_for_the_same_customer_conflict(bool rowExists)
    {
        var customerId = await _app.CustomerIdAsync("C0001");
        var otherCustomerId = await _app.CustomerIdAsync("C0003");
        if (rowExists)
        {
            await AdvanceAndSaveAsync(customerId);
        }

        // 重ねる前の、行の有無(まだ無ければ主キーの重なり、もうあれば同じ行の書き換えで、DBが断る)
        string[] before = rowExists ? ["C0001:1"] : [];
        Assert.Equal(before, await VersionRowsAsync());

        // 3つの作業のまとまりが、同じ中身を読んで、それぞれ進める(ユースケースの中の、読んでから保存するまでの間)
        await using var first = Factory.Begin();
        await using var second = Factory.Begin();
        await using var other = Factory.Begin();
        await first.CustomerPayments.AdvanceReceivableVersionAsync(customerId);
        await second.CustomerPayments.AdvanceReceivableVersionAsync(customerId);
        await other.CustomerPayments.AdvanceReceivableVersionAsync(otherCustomerId);

        var early = await first.SaveChangesAsync();
        var late = await second.SaveChangesAsync();
        var unrelated = await other.SaveChangesAsync();

        // 先の保存だけが残る(あとの保存は、何も書かない)。別の得意先は、ぶつからない
        Assert.True(early.IsSuccess, early.Error?.Message);
        Assert.Equal(ApplicationErrors.Conflict, late.Error);
        Assert.True(unrelated.IsSuccess, unrelated.Error?.Message);
        Assert.Equal([rowExists ? "C0001:2" : "C0001:1", "C0003:1"], await VersionRowsAsync());
    }

    [Fact(DisplayName = "売掛の版のマイグレーションは、戻すと表が消え(行があっても)、当て直すと、空の表ができて、また進められる")]
    public async Task Migration_can_be_rolled_back_and_reapplied()
    {
        var customerId = await _app.CustomerIdAsync("C0001");
        await AdvanceAndSaveAsync(customerId);

        await using (var db = _app.CreateDbContext())
        {
            var migrations = db.Database.GetMigrations().ToList();
            var previous = migrations[
                migrations.FindIndex(name => name.EndsWith("_AddReceivableVersions", StringComparison.Ordinal)) - 1];
            await db.GetService<IMigrator>().MigrateAsync(previous);
        }

        Assert.Empty(await _app.QueryStringsAsync(
            "SELECT table_name::text FROM information_schema.tables WHERE table_name = 'receivable_versions'"));

        await _app.PrepareDatabaseAsync();

        // 行は、マイグレーションでは入らない(要るときに足される)
        Assert.Empty(await VersionRowsAsync());
        await AdvanceAndSaveAsync(customerId);
        Assert.Equal(["C0001:1"], await VersionRowsAsync());
    }

    /// <summary>新しい作業のまとまりで、得意先の売掛の版を1つ進めて、保存する(通ることを確かめる)。</summary>
    private async Task AdvanceAndSaveAsync(Guid customerId)
    {
        await using var unitOfWork = Factory.Begin();
        await unitOfWork.CustomerPayments.AdvanceReceivableVersionAsync(customerId);
        var saved = await unitOfWork.SaveChangesAsync();
        Assert.True(saved.IsSuccess, saved.Error?.Message);
    }

    /// <summary>売掛の版の行(「得意先のコード:進めた回数」の、得意先のコードの順)。</summary>
    private Task<List<string>> VersionRowsAsync() => _app.QueryStringsAsync(
        "SELECT c.code || ':' || v.revision FROM receivable_versions v JOIN customers c ON c.id = v.customer_id ORDER BY c.code");
}
