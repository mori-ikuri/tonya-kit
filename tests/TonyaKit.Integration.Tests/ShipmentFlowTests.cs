using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Application.Sales;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

public sealed class ShipmentFlowTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "受注を確定すると、出荷待ちの出荷ができる")]
    public async Task Confirming_an_order_creates_a_pending_shipment()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24), ("P0008", 6));
        Assert.Empty(await _app.Shipments.ListPendingAsync());

        var confirmed = await _app.ConfirmAsync(id);

        Assert.True(confirmed.IsSuccess, confirmed.Error?.Message);
        Assert.Equal(SalesOrderStatus.Confirmed, (await _app.SalesOrders.FindAsync(id))!.Status);

        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.Equal("SH-2601-0001", pending.Number);
        Assert.Equal("SO-2601-0001", pending.SalesOrderNumber);
        Assert.Equal("みなも東町ストア", pending.CustomerName);
        Assert.Equal(["緑茶 500ml", "食器用洗剤 詰替"], pending.Lines.Select(line => line.ProductName));
        Assert.Equal([24, 6], pending.Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "出荷を確定すると、出荷も受注も出荷済みになり、出荷待ちから消える")]
    public async Task Confirming_a_shipment_ships_the_order()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());

        // 出荷は、日付が変わってから(日本時間の 1/6)
        _app.Clock.Advance(TimeSpan.FromDays(1));
        var shipped = await _app.ConfirmShipmentAsync(pending.Id);

        Assert.True(shipped.IsSuccess, shipped.Error?.Message);
        Assert.Empty(await _app.Shipments.ListPendingAsync());
        Assert.Equal(SalesOrderStatus.Shipped, (await _app.SalesOrders.FindAsync(id))!.Status);

        await using var db = _app.CreateDbContext();
        var shipment = await db.Shipments.SingleAsync(s => s.Id == pending.Id);
        Assert.Equal(ShipmentStatus.Shipped, shipment.Status);
        Assert.Equal(new DateOnly(2026, 1, 6), shipment.ShippedOn);
    }

    [Fact(DisplayName = "確定した受注は、もう書き換えられず、二度は確定できない")]
    public async Task Confirmed_order_cannot_be_edited_or_confirmed_again()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);

        // 確定したあとの画面(新しい版)から送っても、通らない
        var opened = await _app.OpenAsync(id);
        var edited = await _app.SalesOrders.SaveDraftAsync(opened with
        {
            CustomerId = await _app.CustomerIdAsync("C0002"),
            Lines = [await _app.LineAsync("P0002", 1)],
        });
        var confirmedAgain = await _app.SalesOrders.ConfirmAsync(opened, TestApp.OfficeClerk);

        // 確定は、画面の中身の保存と1つのまとまりなので、二度めの確定も「書き換えられない」で止まる
        Assert.Equal(SalesErrors.NotEditable, edited.Error);
        Assert.Equal(SalesErrors.NotEditable, confirmedAgain.Error);

        // 中身は、確定したときのまま
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.NotNull(order);
        Assert.Equal("みなも東町ストア", order.CustomerName);
        Assert.Equal(["P0001"], order.Lines.Select(line => line.ProductCode));
        Assert.Single(await _app.Shipments.ListPendingAsync());

        // 通らなかった確定で、出荷の番号を使っていないので、次の出荷が2番になる
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var next = await _app.SaveDraftAsync("C0002", ("P0002", 2));
        await _app.ConfirmAsync(next);
        Assert.Equal(
            ["SH-2601-0001", "SH-2601-0002"],
            (await _app.Shipments.ListPendingAsync()).Select(shipment => shipment.Number));
    }

    [Fact(DisplayName = "明細のない受注は確定できず、出荷もできない")]
    public async Task Order_without_lines_cannot_be_confirmed()
    {
        var id = await _app.SaveDraftAsync("C0001");

        var confirmed = await _app.ConfirmAsync(id);

        Assert.Equal(SalesErrors.NoLines, confirmed.Error);
        Assert.Equal(SalesOrderStatus.Draft, (await _app.SalesOrders.FindAsync(id))!.Status);
        Assert.Empty(await _app.Shipments.ListPendingAsync());
    }

    [Fact(DisplayName = "同じ出荷を、二度は確定できない")]
    public async Task Shipment_cannot_be_confirmed_twice()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        await _app.ConfirmShipmentAsync(pending.Id);

        var again = await _app.ConfirmShipmentAsync(pending.Id);
        var missing = await _app.ConfirmShipmentAsync(Guid.CreateVersion7());

        Assert.Equal(SalesErrors.AlreadyShipped, again.Error);
        Assert.Equal(ApplicationErrors.ShipmentNotFound, missing.Error);
    }

    [Fact(DisplayName = "出荷待ちは、古い順に並ぶ")]
    public async Task Pending_shipments_are_oldest_first()
    {
        var first = await _app.SaveDraftAsync("C0001", ("P0001", 1));
        await _app.ConfirmAsync(first);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await _app.SaveDraftAsync("C0002", ("P0002", 2));
        await _app.ConfirmAsync(second);

        var pending = await _app.Shipments.ListPendingAsync();

        Assert.Equal(["SH-2601-0001", "SH-2601-0002"], pending.Select(shipment => shipment.Number));
        Assert.Equal(["SO-2601-0001", "SO-2601-0002"], pending.Select(shipment => shipment.SalesOrderNumber));
    }
}
