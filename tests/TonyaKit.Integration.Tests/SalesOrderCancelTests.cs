using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TonyaKit.Application;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Integration.Tests;

/// <summary>
/// 受注の取り消し(docs/phase-1.md 1-2 の手順2):確定のあと・出荷の前だけ取り消せる。取り消しは、監査の記録に残る。
/// </summary>
public sealed class SalesOrderCancelTests : IAsyncLifetime
{
    private readonly TestApp _app = new();

    public async Task InitializeAsync() => await _app.PrepareDatabaseAsync();

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact(DisplayName = "確定した受注を取り消すと、取消になり、出荷待ちの出荷も取消になって、出荷待ちから消える")]
    public async Task Cancelling_a_confirmed_order_cancels_its_pending_shipment()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        var pending = Assert.Single(await _app.Shipments.ListPendingAsync());
        var opened = await _app.SalesOrders.FindAsync(id);

        var cancelled = await _app.SalesOrders.CancelAsync(id, opened!.Version, TestApp.OfficeClerk);

        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);
        var order = await _app.SalesOrders.FindAsync(id);
        Assert.Equal(SalesOrderStatus.Cancelled, order!.Status);
        Assert.Equal(order.Version, cancelled.Value.Version);
        Assert.Empty(await _app.Shipments.ListPendingAsync());

        // 取り消した出荷は、消さずに残す
        await using var db = _app.CreateDbContext();
        var shipment = await db.Shipments.AsNoTracking().SingleAsync(candidate => candidate.Id == pending.Id);
        Assert.Equal(ShipmentStatus.Cancelled, shipment.Status);
        Assert.Null(shipment.ShippedOn);
    }

    [Fact(DisplayName = "取り消しは、だれが・いつ・前(確定)と後(取消)つきで、監査の記録に残る")]
    public async Task Cancellation_is_recorded()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        await _app.ConfirmAsync(id);
        _app.Clock.Advance(TimeSpan.FromMinutes(10));
        var opened = await _app.SalesOrders.FindAsync(id);

        var cancelled = await _app.SalesOrders.CancelAsync(id, opened!.Version, TestApp.OfficeClerk);
        Assert.True(cancelled.IsSuccess, cancelled.Error?.Message);

        await using var db = _app.CreateDbContext();
        var log = await db.AuditLogs.AsNoTracking().SingleAsync(candidate => candidate.Action == AuditAction.Cancel);
        Assert.Equal(AuditTargetType.SalesOrder, log.TargetType);
        Assert.Equal(id, log.TargetId);
        Assert.Equal(opened.Number, log.TargetNumber);
        Assert.Equal(TestApp.OfficeClerk.UserId, log.ActorUserId);
        Assert.Equal(TestApp.StartTime.AddMinutes(10), log.OccurredAt);
        Assert.Equal("Confirmed", Status(log.Before));
        Assert.Equal("Cancelled", Status(log.After));
    }

    [Fact(DisplayName = "下書きと出荷済みの受注は、取り消せない(何も変わらず、記録も残らない)")]
    public async Task Draft_and_shipped_orders_cannot_be_cancelled()
    {
        var draftId = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        var shippedId = await _app.SaveDraftAsync("C0001", ("P0008", 6));
        await _app.ConfirmAsync(shippedId);
        await _app.ConfirmShipmentAsync(Assert.Single(await _app.Shipments.ListPendingAsync()).Id);

        var draft = await _app.SalesOrders.FindAsync(draftId);
        var shipped = await _app.SalesOrders.FindAsync(shippedId);
        var cancelDraft = await _app.SalesOrders.CancelAsync(draftId, draft!.Version, TestApp.OfficeClerk);
        var cancelShipped = await _app.SalesOrders.CancelAsync(shippedId, shipped!.Version, TestApp.OfficeClerk);

        Assert.Equal(SalesErrors.NotCancellable, cancelDraft.Error);
        Assert.Equal(SalesErrors.NotCancellable, cancelShipped.Error);
        Assert.Equal(SalesOrderStatus.Draft, (await _app.SalesOrders.FindAsync(draftId))!.Status);
        Assert.Equal(SalesOrderStatus.Shipped, (await _app.SalesOrders.FindAsync(shippedId))!.Status);

        await using var db = _app.CreateDbContext();
        Assert.False(await db.AuditLogs.AnyAsync(log => log.Action == AuditAction.Cancel));
    }

    [Fact(DisplayName = "画面を開いたあとに、ほかの人が更新していたら、取り消さずに「ぶつかった」を返す")]
    public async Task Cancelling_with_a_stale_version_conflicts()
    {
        var id = await _app.SaveDraftAsync("C0001", ("P0001", 24));
        var draftView = await _app.SalesOrders.FindAsync(id);
        await _app.ConfirmAsync(id);

        // 下書きのときに開いた画面(古い版)から取り消そうとする
        var cancelled = await _app.SalesOrders.CancelAsync(id, draftView!.Version, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.Conflict, cancelled.Error);
        Assert.Equal(SalesOrderStatus.Confirmed, (await _app.SalesOrders.FindAsync(id))!.Status);
        Assert.Single(await _app.Shipments.ListPendingAsync());
    }

    [Fact(DisplayName = "無い受注は、取り消せない(見つからない)")]
    public async Task Missing_order_cannot_be_cancelled()
    {
        var cancelled = await _app.SalesOrders.CancelAsync(Guid.CreateVersion7(), default, TestApp.OfficeClerk);

        Assert.Equal(ApplicationErrors.SalesOrderNotFound, cancelled.Error);
    }

    private static string? Status(string? json)
    {
        Assert.NotNull(json);
        return JsonDocument.Parse(json).RootElement.GetProperty("Status").GetString();
    }
}
