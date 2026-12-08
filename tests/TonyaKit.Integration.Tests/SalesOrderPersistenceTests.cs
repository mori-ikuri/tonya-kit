using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

public sealed class SalesOrderPersistenceTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "受注を下書きで保存して、読み出せる")]
    public async Task Draft_is_saved_and_read_back()
    {
        var greenTea = await _app.ProductAsync("P0001");
        var detergent = await _app.ProductAsync("P0008");

        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24), ("P0008", 6));

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
        Assert.Equal(await _app.CustomerIdAsync("C0001"), order.CustomerId);
        Assert.Equal("みなも東町ストア", order.CustomerName);

        // 明細は、入れた順に並び、単価には商品の標準の単価が入る
        Assert.Collection(
            order.Lines,
            line =>
            {
                Assert.Equal(greenTea.Id, line.ProductId);
                Assert.Equal("P0001", line.ProductCode);
                Assert.Equal(24, line.Quantity);
                Assert.Equal(89.50m, line.UnitPrice);
            },
            line =>
            {
                Assert.Equal(detergent.Id, line.ProductId);
                Assert.Equal("P0008", line.ProductCode);
                Assert.Equal(6, line.Quantity);
                Assert.Equal(178m, line.UnitPrice);
            });
    }

    [Fact(DisplayName = "受注日と番号の年月は、日本時間の日付で決まる")]
    public async Task Order_date_and_number_follow_japan_time()
    {
        // 時計は UTC の 1/4 16:30。日本時間では、もう 1/5 になっている
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 1));

        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(new DateOnly(2026, 1, 5), order.OrderDate);
        Assert.Equal("SO-2601-0001", order.Number);
    }

    [Fact(DisplayName = "下書きは、得意先(と納品先)と明細を入れ替えて保存し直せる")]
    public async Task Draft_can_be_saved_again_with_new_lines()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24), ("P0008", 6));
        var number = (await _app.SalesOrders.FindAsync(id))!.Number;
        var customerC = await _app.CustomerIdAsync("C0003");

        // 得意先を変えるときは、納品先も、その得意先のものに選び直す(画面も、得意先を変えると選び直す)
        var opened = await _app.OpenAsync(id);
        var saved = await _app.SalesOrders.SaveDraftAsync(opened with
        {
            CustomerId = customerC,
            ShipToId = await _app.ShipToIdAsync(customerC),
            Lines =
            [
                await _app.LineAsync("P0007", 3),
                await _app.LineAsync("P0001", 12),
                await _app.LineAsync("P0003", 10),
            ],
        });

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.Equal(id, saved.Value.Id);
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(number, order.Number);
        Assert.Equal("みなも西口商店", order.CustomerName);
        Assert.Equal("本店", order.ShipToName);
        Assert.Equal(["P0007", "P0001", "P0003"], order.Lines.Select(line => line.ProductCode));
        Assert.Equal([3, 12, 10], order.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "受注の一覧は、新しい順に並ぶ")]
    public async Task List_is_newest_first()
    {
        var first = await _app.SaveDraftAsync("C0001", ("P0001", 1));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await _app.SaveDraftAsync("C0002", ("P0002", 2), ("P0003", 3));

        var list = await _app.SalesOrders.ListAsync();

        Assert.Equal([second, first], list.Select(order => order.Id));
        Assert.Equal(["SO-2601-0002", "SO-2601-0001"], list.Select(order => order.Number));
        Assert.Equal("食堂みなも亭", list[0].CustomerName);
        Assert.Equal(2, list[0].LineCount);
        Assert.Equal(5, list[0].TotalQuantity);
    }

    [Fact(DisplayName = "入力がまちがっていたら保存せず、番号も進めない")]
    public async Task Invalid_input_is_rejected_without_using_a_number()
    {
        var customerId = await _app.CustomerIdAsync("C0001");
        var productId = (await _app.ProductAsync("P0001")).Id;

        var noCustomer = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(null, null, Guid.Empty, [new SalesOrderDraftLine(productId, 1)]));
        var unknownCustomer = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(null, null, Guid.CreateVersion7(), [new SalesOrderDraftLine(productId, 1)]));
        var noProduct = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(null, null, customerId, [new SalesOrderDraftLine(Guid.Empty, 1)]));
        var unknownProduct = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(null, null, customerId, [new SalesOrderDraftLine(Guid.CreateVersion7(), 1)]));
        var zeroQuantity = await _app.SalesOrders.SaveDraftAsync(
            await _app.DraftAsync(null, null, customerId, [new SalesOrderDraftLine(productId, 0)]));

        Assert.Equal(SalesErrors.CustomerRequired, noCustomer.Error);
        Assert.Equal(ApplicationErrors.CustomerNotFound, unknownCustomer.Error);
        Assert.Equal(SalesErrors.ProductRequired, noProduct.Error);
        Assert.Equal(ApplicationErrors.ProductNotFound, unknownProduct.Error);
        Assert.Equal(SalesErrors.InvalidQuantity, zeroQuantity.Error);
        Assert.Empty(await _app.SalesOrders.ListAsync());

        // 失敗した分で番号を使っていないので、次の受注が1番になる
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 1));
        Assert.Equal("SO-2601-0001", (await _app.SalesOrders.FindAsync(id))!.Number);
    }

    [Fact(DisplayName = "ない受注は、読み出しても保存しても「見つからない」になる")]
    public async Task Missing_order_is_not_found()
    {
        var missing = Guid.CreateVersion7();

        Assert.Null(await _app.SalesOrders.FindAsync(missing));

        // 版は、ない受注では比べる相手がないので、何を付けても「見つからない」になる
        var draft = await _app.DraftAsync(
            missing, default(RowVersion), await _app.CustomerIdAsync("C0001"), [await _app.LineAsync("P0001", 1)]);

        var saved = await _app.SalesOrders.SaveDraftAsync(draft);
        Assert.Equal(ApplicationErrors.SalesOrderNotFound, saved.Error);

        var confirmed = await _app.SalesOrders.ConfirmAsync(draft, TestApp.OfficeClerk);
        Assert.Equal(ApplicationErrors.SalesOrderNotFound, confirmed.Error);
    }

    [Fact(DisplayName = "新しい受注を、保存と同時に確定できる。明細がなければ確定せず、番号も進めない")]
    public async Task New_order_can_be_confirmed_in_one_step()
    {
        var customerId = await _app.CustomerIdAsync("C0001");

        // 明細がないので、確定できない。受注も出荷もできず、番号も使わない
        var empty = await _app.SalesOrders.ConfirmAsync(
            await _app.DraftAsync(null, null, customerId, []), TestApp.OfficeClerk);
        Assert.Equal(SalesErrors.NoLines, empty.Error);
        Assert.Empty(await _app.SalesOrders.ListAsync());
        Assert.Empty(await _app.Shipments.ListPendingAsync());

        var confirmed = await _app.SalesOrders.ConfirmAsync(
            await _app.DraftAsync(null, null, customerId, [await _app.LineAsync("P0001", 24)]), TestApp.OfficeClerk);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        var order = await _app.SalesOrders.FindAsync(confirmed.Value.Id);
        Assert.NotNull(order);
        Assert.Equal("SO-2601-0001", order.Number);
        Assert.Equal(SalesOrderStatus.Confirmed, order.Status);
        Assert.Equal(["P0001"], order.Lines.Select(line => line.ProductCode));
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal("SH-2601-0001", pending.Number);
        Assert.Equal("SO-2601-0001", pending.SalesOrderNumber);
    }

    [Fact(DisplayName = "すでにある受注を、版を付けずに保存しようとするのは、呼ぶ側のまちがいとして止める")]
    public async Task Saving_an_existing_order_without_a_version_is_a_caller_mistake()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        var withoutVersion = (await _app.OpenAsync(id)) with { Version = null, Lines = [await _app.LineAsync("P0002", 1)] };

        await Assert.ThrowsAsync<ArgumentException>(() => _app.SalesOrders.SaveDraftAsync(withoutVersion));
        await Assert.ThrowsAsync<ArgumentException>(() => _app.SalesOrders.ConfirmAsync(withoutVersion, TestApp.OfficeClerk));

        // 何も変わっていない
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal(SalesOrderStatus.Draft, order.Status);
        Assert.Equal(["P0001"], order.Lines.Select(line => line.ProductCode));
    }
}
