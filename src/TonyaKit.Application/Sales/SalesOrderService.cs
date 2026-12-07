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
    /// <summary>受注の一覧(新しい順)。</summary>
    public Task<IReadOnlyList<SalesOrderSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        queries.ListAllAsync(cancellationToken);

    /// <summary>受注1件の中身。なければ null。</summary>
    public Task<SalesOrderDetail?> FindAsync(Guid id, CancellationToken cancellationToken = default) =>
        queries.FindAsync(id, cancellationToken);

    /// <summary>
    /// 下書きで保存する。新しい受注なら作り、すでにある下書きなら、得意先と明細を入れ替える。
    /// すでにある下書きが、画面を開いたときの版(draft.Version)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// 成功したら、受注の Id と、保存したあとの版を返す。
    /// </summary>
    public Task<Result<SalesOrderSaved>> SaveDraftAsync(
        SalesOrderDraft draft, CancellationToken cancellationToken = default) =>
        SaveAsync(draft, confirmedBy: null, cancellationToken);

    /// <summary>
    /// 確定する:画面の中身を保存し、続けて 下書き → 確定 にして、出荷待ちの出荷を作る。
    /// 保存と確定と監査の記録は、1つの作業のまとまり。全部通るか、何も変わらないかの、どちらかになる
    /// (保存だけ通って、確定は通らなかった、という半端な形を残さない)。
    /// 期0では、受注1件を1回で全部出荷する。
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

        // 単価は、商品の標準の単価を使う(得意先ごとの単価は、期1で入れる)
        var productIds = draft.Lines.Select(line => line.ProductId).Where(id => id != Guid.Empty).Distinct().ToList();
        var unitPrices = await masterData.GetUnitPricesAsync(productIds, cancellationToken);
        var lines = new List<SalesOrderLineInput>(draft.Lines.Count);
        foreach (var line in draft.Lines)
        {
            if (line.ProductId == Guid.Empty)
            {
                return SalesErrors.ProductRequired;
            }

            if (!unitPrices.TryGetValue(line.ProductId, out var unitPrice))
            {
                return ApplicationErrors.ProductNotFound;
            }

            lines.Add(new SalesOrderLineInput(line.ProductId, line.Quantity, unitPrice));
        }

        // 番号を採る前に、明細を確かめる(入力のまちがいで、番号を無駄に進めないため)
        var validated = SalesOrder.ValidateLines(lines);
        if (validated.IsFailure)
        {
            return validated.Error;
        }

        if (confirm && lines.Count == 0)
        {
            return SalesErrors.NoLines;
        }

        var now = clock.GetUtcNow();
        var today = JapanCalendar.DateOf(now);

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

        var replaced = order.ReplaceLines(lines);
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

            var serial = await numbers.NextAsync(DocumentKind.Shipment, cancellationToken);
            var number = DocumentNumber.Format(DocumentNumber.ShipmentPrefix, today, serial);

            var shipment = Shipment.CreateFor(order, Guid.CreateVersion7(now), number);
            if (shipment.IsFailure)
            {
                return shipment.Error;
            }

            unitOfWork.Shipments.Add(shipment.Value);

            unitOfWork.AuditLogs.Record(
                confirmedBy,
                now,
                new AuditTarget(AuditTargetType.SalesOrder, order.Id, order.Number),
                AuditAction.Confirm,
                before,
                SalesOrderSnapshot.Of(order));
        }

        // 受注の中身・確定・出荷・監査の記録を、1回で保存する(全部通るか、何も変わらないか)
        var saved = await unitOfWork.SaveChangesAsync(cancellationToken);
        if (saved.IsFailure)
        {
            return saved.Error;
        }

        return new SalesOrderSaved(order.Id, unitOfWork.SalesOrders.VersionOf(order));
    }
}
