using TonyaKit.Application.Audit;
using TonyaKit.Application.MasterData;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>受注のユースケース(事務のアプリが使う)。</summary>
public sealed class SalesOrderService(
    IUnitOfWorkFactory unitOfWorkFactory,
    ISalesOrderQueries queries,
    IMasterDataQueries masterData,
    IDocumentNumberSequence numbers,
    TimeProvider clock)
{
    private readonly SalesOrderWriter _writer = new(masterData, numbers);
    private readonly BackorderReallocation _reallocation = new(numbers);

    /// <summary>受注の一覧(新しい順)。</summary>
    public Task<IReadOnlyList<SalesOrderSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAllAsync(cancellationToken);

    /// <summary>受注1件の中身。なければ null。</summary>
    public Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>出荷を待っている受注(確定・一部出荷)の一覧(古い順。明細ごとに、引当・出荷済み・受注残つき)。</summary>
    public Task<IReadOnlyList<OpenSalesOrder>> ListOpenAsync(CancellationToken cancellationToken = default) =>
        queries.ListOpenAsync(cancellationToken);

    /// <summary>
    /// 下書きで保存する。新しい受注なら作り、すでにある下書きなら、得意先と明細を入れ替える。
    /// すでにある下書きが、画面を開いたときの版(draft.Version)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// 成功したら、受注の Id と、保存したあとの版を返す。
    /// </summary>
    public Task<Result<SalesOrderSaved>> SaveDraftAsync(
        SalesOrderDraft draft, CancellationToken cancellationToken = default) =>
        SaveAsync(draft, confirmedBy: null, cancellationToken);

    /// <summary>
    /// 確定する:画面の中身を保存し、続けて 下書き → 確定 にして、使える在庫の範囲で引き当てる。
    /// 引き当てた分から、出荷待ちの出荷を作る。足りない分は、受注残になる(在庫が増えたら、古い受注から順に引き当て直す)。
    /// 保存と確定と引当と監査の記録は、1つの作業のまとまり。全部通るか、何も変わらないかの、どちらかになる
    /// (保存だけ通って、確定は通らなかった、という半端な形を残さない)。
    /// </summary>
    public Task<Result<SalesOrderSaved>> ConfirmAsync(
        SalesOrderDraft draft, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return SaveAsync(draft, confirmedBy: actor, cancellationToken);
    }

    /// <summary>
    /// 下書きで保存する。confirmedBy があれば、続けて確定し、その人の操作として監査の記録に残す。
    /// 中身は <see cref="SalesOrderWriter"/>(注文書の取り込みの確定と同じもの)。この作業のまとまりで、1回で保存する。
    /// </summary>
    private async Task<Result<SalesOrderSaved>> SaveAsync(
        SalesOrderDraft draft, Actor? confirmedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);

        await using var unitOfWork = unitOfWorkFactory.Begin();
        var written = await _writer.SaveAsync(unitOfWork, draft, confirmedBy, clock.GetUtcNow(), cancellationToken);
        if (written.IsFailure)
        {
            return written.Error;
        }

        // 受注の中身・確定・引当・出荷・監査の記録を、1回で保存する(全部通るか、何も変わらないか)
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        var order = written.Value;
        return new SalesOrderSaved(order.Id, unitOfWork.SalesOrders.VersionOf(order));
    }

    /// <summary>
    /// 取り消す:確定 → 取消。確定のあと・出荷の前(確定のまま)だけできる。
    /// 引当を戻し、出荷待ちの出荷も取消にする。戻した在庫は、ほかの受注の受注残に、古い順に引き当て直す。
    /// 画面を開いたときの版(version)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// 取り消し・引当の戻しと引き当て直し・監査の記録は、1回で保存する。
    /// </summary>
    public async Task<Result<SalesOrderSaved>> CancelAsync(
        Guid id, RowVersion version, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        await using var unitOfWork = unitOfWorkFactory.Begin();

        var order = await unitOfWork.SalesOrders.FindAsync(id, cancellationToken);
        if (order is null)
        {
            return ApplicationErrors.SalesOrderNotFound;
        }

        if (unitOfWork.SalesOrders.VersionOf(order) != version)
        {
            return ApplicationErrors.Conflict;
        }

        var now = clock.GetUtcNow();
        var before = SalesOrderSnapshot.Of(order);
        var stockLevels = await unitOfWork.Stock.ListAllocatableStockAsync(SalesOrderWriter.ProductIdsOf(order), cancellationToken);
        var cancelled = StockAllocation.Cancel(order, stockLevels);
        if (cancelled.IsFailure)
        {
            return cancelled.Error;
        }

        // まだ倉庫から出していない出荷は、出さない(取消にして、出荷待ちから外す)
        foreach (var shipment in await unitOfWork.Shipments.ListPendingForOrderAsync(order.Id, cancellationToken))
        {
            var shipmentCancelled = shipment.Cancel();
            if (shipmentCancelled.IsFailure)
            {
                return shipmentCancelled.Error;
            }
        }

        // 戻した在庫を、ほかの受注の受注残に、古い受注から順に引き当て直す
        await _reallocation.ReallocateAsync(unitOfWork, stockLevels, now, cancellationToken);

        unitOfWork.AuditLogs.Record(
            actor,
            now,
            new AuditTarget(AuditTargetType.SalesOrder, order.Id, order.Number),
            AuditAction.Cancel,
            before,
            SalesOrderSnapshot.Of(order));

        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new SalesOrderSaved(order.Id, unitOfWork.SalesOrders.VersionOf(order));
    }
}
