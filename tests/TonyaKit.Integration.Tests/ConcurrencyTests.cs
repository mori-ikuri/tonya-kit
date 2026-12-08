using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 更新のぶつかり(同じ伝票を、2人が同時に直した)を、版(xmin)で見つけられること。
/// 見つける間は2つある。
/// (ア)画面を開いてから、保存のために読み直すまでの間:画面が持っている版と、読み直した版を比べる。
/// (イ)読み直してから、保存するまでの間:保存のときに、DBが同じ版で確かめる。
/// </summary>
public sealed class ConcurrencyTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "2人が同じ下書きを開き、1人目が保存したあとに、2人目が古い版で保存すると「ぶつかった」になり、中身は1人目のまま")]
    public async Task Saving_with_a_stale_version_conflicts_and_keeps_the_first_save()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));

        // 2人が、同じ下書きを開く
        var screenOfFirst = await _app.OpenAsync(id);
        var screenOfSecond = await _app.OpenAsync(id);

        // 1人目が、数量を直して保存する
        var savedByFirst = await _app.SalesOrders.SaveDraftAsync(
            screenOfFirst with { Lines = [await _app.LineAsync("P0001", 30)] });
        Assert.True(savedByFirst.IsSuccess, savedByFirst.Error?.Message);

        // 2人目が、開いたときの版のまま、別の中身で保存する
        var savedBySecond = await _app.SalesOrders.SaveDraftAsync(screenOfSecond with
        {
            CustomerId = await _app.CustomerIdAsync("C0002"),
            Lines = [await _app.LineAsync("P0008", 6)],
        });

        Assert.Equal(ApplicationErrors.Conflict, savedBySecond.Error);

        // 中身は、1人目が保存したまま。版も、1人目の保存のあとから動いていない
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
        Assert.Equal("みなも東町ストア", order.CustomerName);
        Assert.Equal(["P0001"], order.Lines.Select(line => line.ProductCode));
        Assert.Equal([30], order.Lines.Select(line => line.Quantity));
        Assert.Equal(savedByFirst.Value.Version, order.Version);

        // 2人目は、入力がまちがっていても、先に「ぶつかった」を知らされる(古い画面のまま、入力を直させない)
        var invalidBySecond = await _app.SalesOrders.SaveDraftAsync(
            screenOfSecond with { CustomerId = Guid.Empty, Lines = [await _app.LineAsync("P0008", 0)] });
        Assert.Equal(ApplicationErrors.Conflict, invalidBySecond.Error);

        // 2人目が、開き直してから保存すれば、通る
        var reopenedBySecond = await _app.OpenAsync(id);
        var savedAgain = await _app.SalesOrders.SaveDraftAsync(
            reopenedBySecond with { Lines = [await _app.LineAsync("P0008", 6)] });
        Assert.True(savedAgain.IsSuccess, savedAgain.Error?.Message);
        Assert.Equal(["P0008"], (await _app.SalesOrders.FindAsync(id))!.Lines.Select(line => line.ProductCode));
    }

    [Fact(DisplayName = "古い版で確定すると「ぶつかった」になり、下書きのまま。出荷はできず、出荷の番号も進まない")]
    public async Task Confirming_with_a_stale_version_conflicts_and_changes_nothing()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));

        var screenOfFirst = await _app.OpenAsync(id);
        var screenOfSecond = await _app.OpenAsync(id);

        // 1人目が、数量を直して保存する
        var savedByFirst = await _app.SalesOrders.SaveDraftAsync(
            screenOfFirst with { Lines = [await _app.LineAsync("P0001", 30)] });
        Assert.True(savedByFirst.IsSuccess, savedByFirst.Error?.Message);

        // 2人目が、開いたときの版のまま、確定する(画面の中身は、古い数量のまま)
        var confirmedBySecond = await _app.SalesOrders.ConfirmAsync(screenOfSecond, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, confirmedBySecond.Error);

        // 下書きのままで、中身は1人目が保存したまま。出荷は、できていない
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
        Assert.Equal([30], order.Lines.Select(line => line.Quantity));
        Assert.Equal(savedByFirst.Value.Version, order.Version);
        Assert.Empty(await _app.Shipments.ListPendingAsync());

        // 出荷の番号を使っていないので、開き直して確定すると、出荷は1番になる
        var confirmedAgain = await _app.ConfirmAsync(id);
        Assert.True(confirmedAgain.IsSuccess, confirmedAgain.Error?.Message);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal("SH-2601-0001", pending.Number);
        Assert.Equal([30], pending.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "保存のあとは、返ってきた版で、続けて保存と確定ができる(自分の保存とは、ぶつからない)")]
    public async Task After_saving_the_same_person_can_save_and_confirm_again()
    {
        var customerId = await _app.CustomerIdAsync("C0001");

        // 新しい受注を保存する(版は要らない)。返ってきた版は、DBの今の版と同じ
        var created = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(null, null, customerId, [await _app.LineAsync("P0001", 24)]));
        Assert.True(created.IsSuccess, created.Error?.Message);
        var id = created.Value.Id;
        Assert.Equal((await _app.SalesOrders.FindAsync(id))!.Version, created.Value.Version);

        // 読み直さずに、返ってきた版で、続けて保存する
        var savedAgain = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(id, created.Value.Version, customerId, [await _app.LineAsync("P0001", 30)]));
        Assert.True(savedAgain.IsSuccess, savedAgain.Error?.Message);
        Assert.NotEqual(created.Value.Version, savedAgain.Value.Version);
        Assert.Equal((await _app.SalesOrders.FindAsync(id))!.Version, savedAgain.Value.Version);

        // 中身を変えずに保存しても、通る
        var savedSame = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(id, savedAgain.Value.Version, customerId, [await _app.LineAsync("P0001", 30)]));
        Assert.True(savedSame.IsSuccess, savedSame.Error?.Message);

        // 続けて、確定する(中身を直しながら)
        var confirmed = await _app.SalesOrders.ConfirmAsync(
            await _app.DraftAsync(
                id, savedSame.Value.Version, customerId, [await _app.LineAsync("P0001", 36), await _app.LineAsync("P0008", 6)]),
            TestApp.OfficeClerk);
        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(["P0001", "P0008"], order.Lines.Select(line => line.ProductCode));
        Assert.Equal([36, 6], order.Lines.Select(line => line.Quantity));
        Assert.Equal(confirmed.Value.Version, order.Version);

        // 出荷待ちには、確定のときに保存した中身が出る
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal([36, 6], pending.Lines.Select(line => line.Quantity));

        // 自分の古い版(1つ前の保存のときの版)を使うと、自分の保存ともぶつかる
        var stale = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(id, savedAgain.Value.Version, customerId, [await _app.LineAsync("P0001", 1)]));
        Assert.Equal(ApplicationErrors.Conflict, stale.Error);
    }

    [Fact(DisplayName = "明細を直している間に、ほかの人が確定したら、保存は「ぶつかった」になる")]
    public async Task Editing_lines_conflicts_with_a_concurrent_confirm()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        var otherProduct = await _app.ProductAsync("P0008");
        var factory = _app.Get<IUnitOfWorkFactory>();

        // 2人が、同じ下書きを読み出す((イ)の間:どちらも、保存のために読み直したあと)
        await using var first = factory.Begin();
        await using var second = factory.Begin();
        var orderOfFirst = await first.SalesOrders.FindAsync(id);
        var orderOfSecond = await second.SalesOrders.FindAsync(id);
        Assert.NotNull(orderOfFirst);
        Assert.NotNull(orderOfSecond);

        // 1人目が、先に確定する
        Assert.True(orderOfFirst.Confirm().IsSuccess);
        Assert.True((await first.SaveChangesAsync()).IsSuccess);

        // 2人目は、明細だけを直して保存する(受注の行そのものは変えていない)
        var replaced = orderOfSecond.ReplaceLines(
            [new SalesOrderLineInput(otherProduct.Id, 6, otherProduct.UnitPrice)]);
        Assert.True(replaced.IsSuccess);
        var saved = await second.SaveChangesAsync();

        Assert.Equal(ApplicationErrors.Conflict, saved.Error);

        // 確定した伝票は、書き換わっていない
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(["P0001"], order.Lines.Select(line => line.ProductCode));
        Assert.Equal([24], order.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "同じ出荷を2人が同時に確定したら、後の人は「ぶつかった」になる")]
    public async Task Confirming_the_same_shipment_twice_at_once_conflicts()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        var productIds = new[] { (await _app.ProductAsync("P0001")).Id };
        var factory = _app.Get<IUnitOfWorkFactory>();
        var now = _app.Clock.GetUtcNow();

        // 2人とも、確定する前の出荷・受注・在庫を読み出す(画面の版の確かめは、2人とも通ったあと)
        await using var first = factory.Begin();
        await using var second = factory.Begin();
        var shipmentOfFirst = await first.Shipments.FindAsync(pending.Id);
        var orderOfFirst = await first.SalesOrders.FindAsync(id);
        var stockOfFirst = await first.Stock.ListAllocatableStockAsync(productIds);
        var shipmentOfSecond = await second.Shipments.FindAsync(pending.Id);
        var orderOfSecond = await second.SalesOrders.FindAsync(id);
        var stockOfSecond = await second.Stock.ListAllocatableStockAsync(productIds);
        Assert.NotNull(shipmentOfFirst);
        Assert.NotNull(orderOfFirst);
        Assert.NotNull(shipmentOfSecond);
        Assert.NotNull(orderOfSecond);

        Assert.True(shipmentOfFirst.Confirm(orderOfFirst, stockOfFirst, now).IsSuccess);
        Assert.True((await first.SaveChangesAsync()).IsSuccess);

        Assert.True(shipmentOfSecond.Confirm(orderOfSecond, stockOfSecond, now).IsSuccess);
        var saved = await second.SaveChangesAsync();

        // 在庫は1回分だけ減る(二重に出荷しない)
        Assert.Equal(ApplicationErrors.Conflict, saved.Error);
        Assert.Equal(
            ["216"],
            await _app.QueryStringsAsync(
                "SELECT s.quantity::text FROM stock_levels s JOIN products p ON p.id = s.product_id WHERE p.code = 'P0001'"));
    }
}
