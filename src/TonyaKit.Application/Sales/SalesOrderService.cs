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

    /// <summary>下書きで保存する。confirmedBy があれば、続けて確定し、その人の操作として監査の記録に残す。</summary>
    private async Task<Result<SalesOrderSaved>> SaveAsync(
        SalesOrderDraft draft, Actor? confirmedBy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var confirm = confirmedBy is not null;

        if (draft.Id is not null && draft.Version is null)
        {
            // 業務のきまりの違反ではなく、呼ぶ側のまちがい。版なしで通すと、ぶつかりを見つけられなくなる
            throw new ArgumentException("すでにある受注を保存するときは、読み出したときの版が要ります。", nameof(draft));
        }

        await using var unitOfWork = unitOfWorkFactory.Begin();

        SalesOrder? existing = null;
        if (draft.Id is { } orderId)
        {
            existing = await unitOfWork.SalesOrders.FindAsync(orderId, cancellationToken);
            if (existing is null)
            {
                return ApplicationErrors.SalesOrderNotFound;
            }

            // 画面を開いてから、いま読み直すまでの間に、ほかの人が更新していないかを確かめる。
            // 何かを変える前、番号を採る前、入力を確かめる前に行う(古い画面のまま、入力を直させない)。
            // いま読み直してから保存するまでの間の更新は、保存のときに、同じ版で見つける(IUnitOfWork.SaveChangesAsync)。
            if (unitOfWork.SalesOrders.VersionOf(existing) != draft.Version)
            {
                return ApplicationErrors.Conflict;
            }

            // 確定した受注は、書き換えない。入力を確かめるより先に断る(入力のまちがいより、こちらが本当の理由)
            if (existing.Status != SalesOrderStatus.Draft)
            {
                return SalesErrors.NotEditable;
            }
        }

        // 監査の記録の「前」。中身を入れ替える前に写しておく(新しい受注には、前はない)
        var before = existing is null ? null : SalesOrderSnapshot.Of(existing);

        if (draft.CustomerId == Guid.Empty)
        {
            return SalesErrors.CustomerRequired;
        }

        if (!await masterData.CustomerExistsAsync(draft.CustomerId, cancellationToken))
        {
            return ApplicationErrors.CustomerNotFound;
        }

        // 納品先は、その得意先のものだけ。確定には要る
        var shipToId = draft.ShipToId == Guid.Empty ? null : draft.ShipToId;
        if (shipToId is { } chosenShipToId)
        {
            var owner = await masterData.FindShipToCustomerIdAsync(chosenShipToId, cancellationToken);
            if (owner is null)
            {
                return ApplicationErrors.ShipToNotFound;
            }

            if (owner != draft.CustomerId)
            {
                return SalesErrors.ShipToNotOfCustomer;
            }
        }
        else if (confirm)
        {
            return SalesErrors.ShipToRequired;
        }

        var lines = await ToLineInputsAsync(draft, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var now = clock.GetUtcNow();
        var today = JapanCalendar.DateOf(now);

        // 番号を採る前に、明細と希望の納期を確かめる(入力のまちがいで、番号を無駄に進めないため)
        var validated = SalesOrder.ValidateLines(lines.Value);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        if (confirm && lines.Value.Count == 0)
        {
            return SalesErrors.NoLines;
        }

        var datesChecked = SalesOrder.ValidateRequestedDeliveryDate(
            existing?.OrderDate ?? today, draft.RequestedDeliveryDate);
        if (datesChecked.IsFailure)
        {
            return datesChecked.Error;
        }

        SalesOrder order;
        if (existing is null)
        {
            var serial = await numbers.NextAsync(DocumentKind.SalesOrder, cancellationToken);
            var number = DocumentNumber.Format(DocumentNumber.SalesOrderPrefix, today, serial);

            var created = SalesOrder.CreateDraft(Guid.CreateVersion7(now), number, draft.CustomerId, today);
            if (created.IsFailure)
            {
                return created.Error;
            }

            order = created.Value;
            unitOfWork.SalesOrders.Add(order);
        }
        else
        {
            order = existing;
            var changed = order.ChangeCustomer(draft.CustomerId);
            if (changed.IsFailure)
            {
                return changed.Error;
            }
        }

        var shipToChanged = order.ChangeShipTo(shipToId);
        if (shipToChanged.IsFailure)
        {
            return shipToChanged.Error;
        }

        var dateChanged = order.ChangeRequestedDeliveryDate(draft.RequestedDeliveryDate);
        if (dateChanged.IsFailure)
        {
            return dateChanged.Error;
        }

        var replaced = order.ReplaceLines(lines.Value);
        if (replaced.IsFailure)
        {
            return replaced.Error;
        }

        if (confirmedBy is not null)
        {
            var confirmed = order.Confirm();
            if (confirmed.IsFailure)
            {
                return confirmed.Error;
            }

            // 使える在庫の範囲で引き当て、引き当てた分から、出荷待ちの出荷を作る。足りない分は、受注残になる
            var stockLevels = await unitOfWork.Stock.ListAllocatableStockAsync(ProductIdsOf(order), cancellationToken);
            if (StockAllocation.AllocateBackorders(order, stockLevels) > 0)
            {
                await _reallocation.PrepareShipmentAsync(unitOfWork, order, now, cancellationToken);
            }

            unitOfWork.AuditLogs.Record(
                confirmedBy,
                now,
                new AuditTarget(AuditTargetType.SalesOrder, order.Id, order.Number),
                AuditAction.Confirm,
                before,
                SalesOrderSnapshot.Of(order));
        }

        // 受注の中身・確定・引当・出荷・監査の記録を、1回で保存する(全部通るか、何も変わらないか)
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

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
        var stockLevels = await unitOfWork.Stock.ListAllocatableStockAsync(ProductIdsOf(order), cancellationToken);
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

    /// <summary>
    /// 画面の明細を、受注の明細の中身にする。数量はバラの数に直し(ケースは入数を掛ける)、
    /// 単価が入っていなければ、得意先ごとの単価か、なければ商品の標準の単価を入れる。
    /// </summary>
    private async Task<Result<IReadOnlyList<SalesOrderLineInput>>> ToLineInputsAsync(
        SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        var productIds = draft.Lines.Select(line => line.ProductId).Where(id => id != Guid.Empty).Distinct().ToList();
        var terms = productIds.Count == 0
            ? new Dictionary<Guid, ProductTerms>()
            : await masterData.GetProductTermsAsync(draft.CustomerId, productIds, cancellationToken);

        var lines = new List<SalesOrderLineInput>(draft.Lines.Count);
        foreach (var line in draft.Lines)
        {
            if (line.ProductId == Guid.Empty)
            {
                return SalesErrors.ProductRequired;
            }

            if (!terms.TryGetValue(line.ProductId, out var product))
            {
                return ApplicationErrors.ProductNotFound;
            }

            var pieces = QuantityConversion.ToPieces(line.Quantity, line.Unit, product.UnitsPerCase);
            if (pieces.IsFailure)
            {
                return pieces.Error;
            }

            lines.Add(new SalesOrderLineInput(line.ProductId, pieces.Value, line.UnitPrice ?? product.DefaultUnitPrice));
        }

        return lines;
    }

    private static List<Guid> ProductIdsOf(SalesOrder order) =>
        order.Lines.Select(line => line.ProductId).Distinct().ToList();
}
