using TonyaKit.Application.Audit;
using TonyaKit.Application.MasterData;
using TonyaKit.Domain;
using TonyaKit.Domain.Audit;
using TonyaKit.Domain.Sales;

namespace TonyaKit.Application.Sales;

/// <summary>
/// 受注の下書きの保存と確定の中身。受注の画面(<see cref="SalesOrderService"/>)と、注文書の取り込みの確定が使う。
/// 作業のまとまりは呼ぶ側が渡し、保存(SaveChangesAsync)も呼ぶ側がする。だから、呼ぶ側のほかの変更
/// (注文書の取り込みなら、原本の保存・呼び名の表・取り込みの確定)と、1回で保存できる(全部通るか、何も変わらないか)。
/// </summary>
internal sealed class SalesOrderWriter(IMasterDataQueries masterData, IDocumentNumberSequence numbers)
{
    private readonly BackorderReallocation _reallocation = new(numbers);

    /// <summary>
    /// 画面の中身を、受注に入れる。新しい受注なら作り(番号を採る)、すでにある下書きなら、得意先と明細を入れ替える。
    /// confirmedBy があれば、続けて確定し、使える在庫の範囲で引き当て、引き当てた分から出荷待ちの出荷を用意し、
    /// その人の操作として監査の記録を足す。
    /// すでにある下書きが、画面を開いたときの版(draft.Version)から変わっていたら、何も変えずに「ぶつかった」を返す。
    /// 業務の決まりに反していれば、失敗を返す(番号を採る前に確かめられるものは、先に確かめる。
    /// 金額の上限(<see cref="SalesOrder.MaxAmount"/>)も、番号を採る前に、会社の設定の端数処理で確かめる)。
    /// </summary>
    /// <param name="unitOfWork">呼ぶ側の作業のまとまり。保存はしない。</param>
    /// <param name="draft">画面の中身。</param>
    /// <param name="confirmedBy">確定する人。下書きの保存だけなら null。</param>
    /// <param name="now">いまの時刻(受注日は、この時刻の日本時間の日付)。</param>
    /// <param name="cancellationToken">取り消しの合図。</param>
    public async Task<Result<SalesOrder>> SaveAsync(
        IUnitOfWork unitOfWork,
        SalesOrderDraft draft,
        Actor? confirmedBy,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(draft);
        var confirm = confirmedBy is not null;

        if (draft.Id is not null && draft.Version is null)
        {
            // 業務のきまりの違反ではなく、呼ぶ側のまちがい。版なしで通すと、ぶつかりを見つけられなくなる
            throw new ArgumentException("すでにある受注を保存するときは、読み出したときの版が要ります。", nameof(draft));
        }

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

        var today = JapanCalendar.DateOf(now);

        // 番号を採る前に、明細と希望の納期と金額の上限を確かめる(入力のまちがいで、番号を無駄に進めないため)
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

        // 番号を採る前に、金額の上限も確かめる(けた外れの数量や単価で、番号を無駄に進めないため)。
        // 端数処理は、売上や、注文書の取り込みの原本の金額と同じく、この作業のまとまりで読んだ会社の設定のもの。
        // 取り込みの確定は、このあと同じ作業のまとまりで、同じ式・同じ端数処理で原本の金額を出すので、
        // ここを通った受注は、番号を採ったあとに、保存した書類の金額の上限で断られない
        var settings = await unitOfWork.CompanySettings.FindAsync(cancellationToken);
        var amountsChecked = SalesOrder.ValidateAmounts(lines.Value, settings?.RoundingMode ?? RoundingMode.Floor);
        if (amountsChecked.IsFailure)
        {
            return amountsChecked.Error;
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

        return order;
    }

    /// <summary>受注の明細の商品(重なりなし)。</summary>
    internal static List<Guid> ProductIdsOf(SalesOrder order) =>
        order.Lines.Select(line => line.ProductId).Distinct().ToList();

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
}
