using TonyaKit.Domain.Sales;
using TonyaKit.Infrastructure.SampleData;

namespace TonyaKit.Integration.Tests;

/// <summary>取引先の利用者には、自分の会社(結びついている得意先)の受注だけが返ること。</summary>
public sealed class PartnerOrderTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "取引先の利用者には、自分の会社の受注だけが返る")]
    public async Task Partner_sees_only_orders_of_their_own_company()
    {
        // 得意先A(C0001)に2件、得意先B(C0002)に1件、得意先C(C0003)に1件
        await _app.SaveDraftAsync("C0001", ("P0001", 24));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.SaveDraftAsync("C0002", ("P0002", 12));
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        var confirmed = await _app.SaveDraftAsync("C0001", ("P0008", 6), ("P0003", 2));
        await _app.SalesOrders.ConfirmAsync(confirmed);
        _app.Clock.Advance(TimeSpan.FromMinutes(1));
        await _app.SaveDraftAsync("C0003", ("P0007", 3));

        var forPartnerA = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.PartnerA));
        var forPartnerB = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.PartnerB));

        // 得意先Aの担当には、Aの2件だけ(新しい順)
        Assert.NotNull(forPartnerA);
        Assert.Equal("みなも東町ストア", forPartnerA.CustomerName);
        Assert.Equal(["SO-2601-0003", "SO-2601-0001"], forPartnerA.Orders.Select(order => order.Number));
        Assert.Equal(SalesOrderStatus.Confirmed, forPartnerA.Orders[0].Status);
        Assert.Equal(["食器用洗剤 詰替", "食塩 1kg"], forPartnerA.Orders[0].Lines.Select(line => line.ProductName));
        Assert.Equal([6, 2], forPartnerA.Orders[0].Lines.Select(line => line.Quantity));
        Assert.Equal(["緑茶 500ml"], forPartnerA.Orders[1].Lines.Select(line => line.ProductName));

        // 得意先Bの担当には、Bの1件だけ
        Assert.NotNull(forPartnerB);
        Assert.Equal("食堂みなも亭", forPartnerB.CustomerName);
        Assert.Equal(["SO-2601-0002"], forPartnerB.Orders.Select(order => order.Number));
        Assert.Equal(["麦茶 2L"], forPartnerB.Orders[0].Lines.Select(line => line.ProductName));
    }

    [Fact(DisplayName = "注文がまだない取引先には、空の一覧が返る")]
    public async Task Partner_without_orders_gets_an_empty_list()
    {
        await _app.SaveDraftAsync("C0001", ("P0001", 24));

        var forPartnerB = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.PartnerB));

        Assert.NotNull(forPartnerB);
        Assert.Empty(forPartnerB.Orders);
    }

    [Fact(DisplayName = "得意先に結びついていない利用者と、いない利用者には、何も返さない")]
    public async Task Users_without_a_customer_get_nothing()
    {
        await _app.SaveDraftAsync("C0001", ("P0001", 24));

        var forOffice = await _app.PartnerOrders.ListForUserAsync(await _app.UserIdAsync(SampleAccounts.Office));
        var forUnknown = await _app.PartnerOrders.ListForUserAsync(Guid.CreateVersion7());

        Assert.Null(forOffice);
        Assert.Null(forUnknown);
    }
}
