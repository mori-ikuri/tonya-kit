using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 取引先の利用者には、自分の会社(結びついている得意先)の受注だけが返ること。
/// そのうち、下書きは返らず、確定・一部出荷・出荷済み・取消が返ること。
/// </summary>
public sealed class PartnerOrderTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "取引先の利用者には、自分の会社の受注だけが返る")]
    public async Task Partner_sees_only_orders_of_their_own_company()
    {
        // 得意先A(C0001)に2件、得意先B(C0002)に1件、得意先C(C0003)に1件。どれも確定する
        // (下書きは、どの取引先にも返らないので、「自分の会社の分だけ」は、確定した受注で確かめる)
        var firstOfA = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(firstOfA);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0002", ("P0002", 12)));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0001", ("P0008", 6), ("P0003", 2)));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0003", ("P0007", 3)));

        // 得意先Aの1件めだけ、出荷まで済ませる
        var shipmentOfFirst = (await _app.Shipments.ListPendingAsync()).Single(s => s.SalesOrderNumber == "SO-2601-0001");
        Assert.True((await _app.ConfirmShipmentAsync(shipmentOfFirst.Id)).IsSuccess);

        var forPartnerA = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.PartnerA));
        var forPartnerB = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.PartnerB));

        // 得意先Aの担当には、Aの2件だけ(新しい順)。確定も、出荷済みも返る
        Assert.NotNull(forPartnerA);
        Assert.Equal("みなも東町ストア", forPartnerA.CustomerName);
        Assert.Equal(["SO-2601-0003", "SO-2601-0001"], forPartnerA.Orders.Select(order => order.Number));
        Assert.Equal(
            [SalesOrderStatus.Confirmed, SalesOrderStatus.Shipped], forPartnerA.Orders.Select(order => order.Status));
        Assert.Equal(["食器用洗剤 詰替", "食塩 1kg"], forPartnerA.Orders[0].Lines.Select(line => line.ProductName));
        Assert.Equal([6, 2], forPartnerA.Orders[0].Lines.Select(line => line.Quantity));
        Assert.Equal(["緑茶 500ml"], forPartnerA.Orders[1].Lines.Select(line => line.ProductName));

        // 得意先Bの担当には、Bの1件だけ
        Assert.NotNull(forPartnerB);
        Assert.Equal("食堂みなも亭", forPartnerB.CustomerName);
        Assert.Equal(["SO-2601-0002"], forPartnerB.Orders.Select(order => order.Number));
        Assert.Equal(["麦茶 2L"], forPartnerB.Orders[0].Lines.Select(line => line.ProductName));
    }

    [Fact(DisplayName = "下書きは、取引先の窓口には返らない。確定すると返り、出荷すると出荷済みで返る")]
    public async Task Draft_is_not_returned_to_the_partner_until_it_is_confirmed()
    {
        var partnerA = await _app.UserIdAsync(SampleAccounts.PartnerA);

        // 下書きのうちは、返らない(事務の一覧には、出ている)
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24), ("P0008", 6));
        var whileDraft = await _app.PartnerOrders.ListForUserAsync(partnerA);
        Assert.NotNull(whileDraft);
        Assert.Equal("みなも東町ストア", whileDraft.CustomerName);
        Assert.Empty(whileDraft.Orders);
        Assert.Single(await _app.SalesOrders.ListAsync());

        // 確定すると、明細つきで返る
        Assert.True((await _app.ConfirmAsync(id)).IsSuccess);
        var afterConfirm = await _app.PartnerOrders.ListForUserAsync(partnerA);
        Assert.NotNull(afterConfirm);
        var confirmed = Assert.Single(afterConfirm.Orders);
        Assert.Equal("SO-2601-0001", confirmed.Number);
        Assert.Equal(SalesOrderStatus.Confirmed, confirmed.Status);
        Assert.Equal(["緑茶 500ml", "食器用洗剤 詰替"], confirmed.Lines.Select(line => line.ProductName));
        Assert.Equal([24, 6], confirmed.Lines.Select(line => line.Quantity));

        // 出荷すると、出荷済みで返る
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.True((await _app.ConfirmShipmentAsync(pending.Id)).IsSuccess);
        var afterShipment = await _app.PartnerOrders.ListForUserAsync(partnerA);
        Assert.NotNull(afterShipment);
        Assert.Equal(SalesOrderStatus.Shipped, Assert.Single(afterShipment.Orders).Status);

        // 同じ得意先に、別の下書きがあっても、返るのは確定した分だけ(下書きの明細も、混ざらない)
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.SaveDraftAsync("C0001", ("P0002", 12));
        var withAnotherDraft = await _app.PartnerOrders.ListForUserAsync(partnerA);
        Assert.NotNull(withAnotherDraft);
        var only = Assert.Single(withAnotherDraft.Orders);
        Assert.Equal("SO-2601-0001", only.Number);
        Assert.Equal(["緑茶 500ml", "食器用洗剤 詰替"], only.Lines.Select(line => line.ProductName));
    }

    [Fact(DisplayName = "一部出荷した注文は一部出荷、取り消した注文は取消の状態で、取引先の窓口に返る")]
    public async Task Partially_shipped_and_cancelled_orders_are_returned()
    {
        var partnerA = await _app.UserIdAsync(SampleAccounts.PartnerA);

        // P0012 は在庫が4本だけ。6本の注文は、4本を出荷して一部出荷になる
        var partial = await _app.SaveDraftAsync("C0001", ("P0012", 6));
        Assert.True((await _app.ConfirmAsync(partial)).IsSuccess);
        var shipment = Assert.Single(await _app.Shipments.ListPendingAsync());
        Assert.True((await _app.ConfirmShipmentAsync(shipment.Id)).IsSuccess);

        // もう1件は、確定してから取り消す
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var cancelled = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        Assert.True((await _app.ConfirmAsync(cancelled)).IsSuccess);
        var opened = await _app.SalesOrders.FindAsync(cancelled);
        Assert.True((await _app.SalesOrders.CancelAsync(cancelled, opened!.Version, TestApp.OfficeClerk)).IsSuccess);

        var list = await _app.PartnerOrders.ListForUserAsync(partnerA);

        Assert.NotNull(list);
        Assert.Equal(
            [("SO-2601-0002", SalesOrderStatus.Cancelled), ("SO-2601-0001", SalesOrderStatus.PartiallyShipped)],
            list.Orders.Select(order => (order.Number, order.Status)));
        Assert.Equal(["ミネラルウォーター 2L"], list.Orders[1].Lines.Select(line => line.ProductName));
        Assert.Equal([6], list.Orders[1].Lines.Select(line => line.Quantity));
    }

    [Fact(DisplayName = "注文がまだない取引先には、空の一覧が返る")]
    public async Task Partner_without_orders_gets_an_empty_list()
    {
        // 得意先Aには確定した受注があるが、得意先Bには、まだない
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0001", ("P0001", 24)));

        var forPartnerB = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.PartnerB));

        Assert.NotNull(forPartnerB);
        Assert.Empty(forPartnerB.Orders);
    }

    [Fact(DisplayName = "得意先に結びついていない利用者と、いない利用者には、何も返さない")]
    public async Task Users_without_a_customer_get_nothing()
    {
        await _app.ConfirmAsync(await _app.SaveDraftAsync("C0001", ("P0001", 24)));

        var forOffice = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.Office));
        var forUnknown = await _app.PartnerOrders.ListForUserAsync(Guid.CreateVersion7());

        Assert.Null(forOffice);
        Assert.Null(forUnknown);
    }
}
