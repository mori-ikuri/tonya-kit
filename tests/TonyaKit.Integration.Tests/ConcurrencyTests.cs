using TonyaKit.Application;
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
        var factory = _app.Get<IUnitOfWorkFactory>();
        var today = new DateOnly(2026, 1, 5);

        await using var first = factory.Begin();
        await using var second = factory.Begin();
        var shipmentOfFirst = await first.Shipments.FindAsync(pending.Id);
        var orderOfFirst = await first.SalesOrders.FindAsync(id);
        var shipmentOfSecond = await second.Shipments.FindAsync(pending.Id);
        var orderOfSecond = await second.SalesOrders.FindAsync(id);
        Assert.NotNull(shipmentOfFirst);
        Assert.NotNull(orderOfFirst);
        Assert.NotNull(shipmentOfSecond);
        Assert.NotNull(orderOfSecond);

        Assert.True(shipmentOfFirst.Confirm(orderOfFirst, today).IsSuccess);
        Assert.True((await first.SaveChangesAsync()).IsSuccess);

        Assert.True(shipmentOfSecond.Confirm(orderOfSecond, today).IsSuccess);
        var saved = await second.SaveChangesAsync();

        Assert.Equal(ApplicationErrors.Conflict, saved.Error);
    }
}
